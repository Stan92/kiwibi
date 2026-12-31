import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { DestroyRef, Injectable, inject, signal } from '@angular/core';
import { Subject, firstValueFrom, takeUntil } from 'rxjs';
import { errorMessage } from './errors';
import { t } from './translation';

/** Le direct d'une caméra, tel que le serveur le propose. */
export interface LiveState {
  on: boolean;
  /** Qui peut le regarder ; seulement pour les administrateurs. */
  readers: string[] | null;
}

interface LiveSession {
  id: string;
  answer: string | null;
  /** Pour une personne : la fin de sa séance, et qui regarde avec elle. */
  until?: string;
  watching?: string[];
  /** Pour un écran mural : les secondes restantes, car son heure n'est pas toujours juste, et s'il peut prolonger. */
  left?: number;
  more?: boolean;
}

/** « ready » : rien ne part de la caméra. « still » : la vidéo continue, mais on demande s'il y a toujours quelqu'un. */
export type LivePhase = 'ready' | 'wait' | 'live' | 'still' | 'failed';

export const PING = 10_000;
/** Une page oubliée ne doit pas garder la caméra ouverte. */
export const ASK_AFTER = 5 * 60_000;
export const ANSWER_WITHIN = 30_000;

/** Regarde une caméra : la liaison vidéo du navigateur, et le signe de vie donné au serveur. Un par page. */
@Injectable()
export class LivePlayer {
  private readonly http = inject(HttpClient);

  readonly phase = signal<LivePhase>('ready');
  readonly stream = signal<MediaStream | null>(null);
  readonly watching = signal<string[]>([]);
  /** Sur un écran mural : la fin prévue, à l'heure de la tablette, et si elle peut être repoussée. */
  readonly ends = signal<number | null>(null);
  readonly more = signal(false);
  /** Ce qui s'est passé, si la vidéo n'est pas venue ou s'est arrêtée d'elle-même. */
  readonly problem = signal<string | null>(null);

  /** Abandonne l'ouverture en cours : le serveur le voit et libère la caméra. */
  private readonly abandoned = new Subject<void>();
  private link: RTCPeerConnection | null = null;
  private session: LiveSession | null = null;
  private sessions = '';
  private pinging: ReturnType<typeof setInterval> | undefined;
  private asking: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    // Une page que personne ne voit n'a pas besoin de la vidéo : onglet caché, téléphone verrouillé.
    const hidden = () => document.hidden && this.stop();
    document.addEventListener('visibilitychange', hidden);
    inject(DestroyRef).onDestroy(() => {
      document.removeEventListener('visibilitychange', hidden);
      this.stop();
    });
  }

  start(device: string, full: boolean): Promise<void> {
    return this.open(`/api/devices/${encodeURIComponent(device)}/live`, '/api/live', { full });
  }

  /** Depuis un écran mural, qui ne connaît que le rang de son widget. */
  startWall(widget: number): Promise<void> {
    return this.open(`/api/wall/widgets/${widget}/live`, '/api/wall/live', {});
  }

  /** « Encore 2 minutes », sur un écran mural. */
  extend(): Promise<void> {
    return this.ping(true);
  }

  private async open(address: string, sessions: string, options: object): Promise<void> {
    this.stop();
    this.sessions = sessions;
    this.phase.set('wait');
    const link = (this.link = new RTCPeerConnection());
    link.addTransceiver('video', { direction: 'recvonly' });
    link.ontrack = ({ track }) => this.link === link && this.stream.set(new MediaStream([track]));
    link.onconnectionstatechange = () => {
      if (this.link !== link) return;
      if (link.connectionState === 'connected') this.shown();
      else if (link.connectionState === 'failed') this.fail(t("La liaison vidéo s'est coupée."));
    };
    try {
      await link.setLocalDescription(await link.createOffer());
      await gathered(link);
      if (this.link !== link) return;
      const session = await firstValueFrom(
        this.http.post<LiveSession>(address, { offer: link.localDescription!.sdp, ...options }).pipe(takeUntil(this.abandoned)),
        { defaultValue: null },
      );
      if (!session) return;
      this.session = session;
      this.told(session);
      this.pinging = setInterval(() => void this.ping(), PING);
      await link.setRemoteDescription({ type: 'answer', sdp: session.answer! });
    } catch (error) {
      if (this.link === link) this.fail(error instanceof HttpErrorResponse ? errorMessage(error) : t("La vidéo n'a pas pu s'ouvrir."));
    }
  }

  /** Quelqu'un est toujours là. */
  stay(): void {
    clearTimeout(this.asking);
    this.phase.set('live');
    this.asking = setTimeout(() => {
      this.phase.set('still');
      this.asking = setTimeout(() => this.stop(), ANSWER_WITHIN);
    }, ASK_AFTER);
  }

  stop(): void {
    this.abandoned.next();
    clearInterval(this.pinging);
    clearTimeout(this.asking);
    const { link, session } = this;
    [this.link, this.session] = [null, null];
    link?.close();
    // Sans réponse, le serveur s'en aperçoit de lui-même : la page ne donne plus signe de vie.
    if (session) this.http.delete(`${this.sessions}/${session.id}`).subscribe({ error: () => {} });
    this.stream.set(null);
    this.watching.set([]);
    this.ends.set(null);
    this.problem.set(null);
    this.phase.set('ready');
  }

  private shown(): void {
    if (this.phase() !== 'wait') return;
    // Un écran mural a sa propre fin, courte : pas de question en plus.
    if (this.ends() === null) this.stay();
    else this.phase.set('live');
  }

  private fail(message: string): void {
    this.stop();
    this.problem.set(message);
    this.phase.set('failed');
  }

  private told({ watching, left, more }: LiveSession): void {
    if (watching) this.watching.set(watching);
    if (left === undefined) return;
    this.ends.set(Date.now() + left * 1000);
    this.more.set(!!more);
  }

  private async ping(more = false): Promise<void> {
    const session = this.session;
    if (!session) return;
    try {
      const told = await firstValueFrom(this.http.post<LiveSession>(`${this.sessions}/${session.id}`, session.until ? null : { more }));
      if (this.session === session) this.told(told);
    } catch (error) {
      // Une coupure passagère : la vidéo a son propre avis. Seul un refus du serveur est une fin.
      if (this.session !== session || !(error instanceof HttpErrorResponse) || error.status !== 404) return;
      const over = Date.now() >= (session.until ? Date.parse(session.until) : this.ends()!);
      this.stop();
      this.problem.set(over ? t('La séance est terminée. Vous pouvez la reprendre.') : t("Le direct a été arrêté."));
    }
  }
}

/** Le serveur vidéo reçoit la demande en une fois : elle attend les adresses de ce navigateur, une seconde au plus. */
function gathered(link: RTCPeerConnection): Promise<void> {
  if (link.iceGatheringState === 'complete') return Promise.resolve();
  return new Promise((resolve) => {
    const late = setTimeout(resolve, 1000);
    link.addEventListener('icegatheringstatechange', () => {
      if (link.iceGatheringState !== 'complete') return;
      clearTimeout(late);
      resolve();
    });
  });
}
