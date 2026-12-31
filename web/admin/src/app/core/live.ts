import { HttpContext, HttpContextToken, HttpInterceptorFn, HttpResourceRequest } from '@angular/common/http';
import { DestroyRef, Injectable, effect, inject, signal, untracked } from '@angular/core';
import { LiveLink } from '@kiwibi/core/live-link';
import { OperatorSession } from './session';

/** Ce que Kiwibi a annoncé depuis la dernière fois : les comptes changés, et "" pour un changement sans compte. */
export interface Changes {
  readonly count: number;
  readonly accounts: ReadonlySet<string>;
}

/**
 * La liaison en direct avec l'administration : Kiwibi annonce les comptes qui changent, et les pages relisent ce
 * qu'elles affichent. Elle suit la session (le cookie), et revient d'elle-même après une coupure.
 */
@Injectable({ providedIn: 'root' })
export class AdminLive {
  private readonly session = inject(OperatorSession);
  private readonly link = new LiveLink('/api/live', (account) => this.announce(typeof account === 'string' ? account : ''));
  private pending = new Set<string>();
  private timer: ReturnType<typeof setTimeout> | undefined;

  private readonly last = signal<Changes>({ count: 0, accounts: new Set() });
  /** Rassemblées sur une seconde : un compte très actif n'envoie pas une page relire sans cesse. */
  readonly changes = this.last.asReadonly();

  constructor() {
    effect(() => {
      const signedIn = this.session.signedIn();
      untracked(() => void this.follow(signedIn));
    });
  }

  private async follow(signedIn: boolean): Promise<void> {
    clearTimeout(this.timer);
    this.timer = undefined;
    await this.link.close();
    if (signedIn) await this.link.open();
  }

  private announce(account: string): void {
    this.pending.add(account);
    this.timer ??= setTimeout(() => {
      this.timer = undefined;
      const accounts = this.pending;
      this.pending = new Set();
      this.last.update((c) => ({ count: c.count + 1, accounts }));
    }, 1000);
  }
}

const BACKGROUND = new HttpContextToken(() => false);
/** Une relecture faite seule : elle ne compte pas comme activité. */
export const background = new HttpContext().set(BACKGROUND, true);

/**
 * La demande d'une ressource (aucune tant que « request » rend undefined), refaite d'elle-même quand Kiwibi annonce un changement, au plus toutes les 2 s. Avec
 * « account », seulement pour ce compte (ou un changement sans compte). Ces relectures ne comptent pas comme
 * activité : la session se ferme quand même après un moment sans geste.
 */
export function liveRequest(
  request: () => string | HttpResourceRequest | undefined, account?: () => string,
): () => HttpResourceRequest | undefined {
  const live = inject(AdminLive);
  const version = signal(0);
  let later: ReturnType<typeof setTimeout> | undefined;
  effect(() => {
    const { count, accounts } = live.changes();
    if (!count || (account && !accounts.has('') && !accounts.has(untracked(account)))) return;
    later ??= setTimeout(() => {
      later = undefined;
      version.update((n) => n + 1);
    }, 2000);
  });
  inject(DestroyRef).onDestroy(() => clearTimeout(later));
  // Une demande que la personne a changée (une recherche, une autre page) reste une activité.
  let before = { key: '', version: 0 };
  return () => {
    const base = request();
    if (base === undefined) return undefined;
    const asked = typeof base === 'string' ? { url: base } : base;
    const now = { key: JSON.stringify(asked), version: version() };
    const alone = now.key === before.key && now.version !== before.version;
    before = now;
    return alone ? { ...asked, context: background } : asked;
  };
}

/** Signale au serveur une relecture faite seule. */
export const backgroundInterceptor: HttpInterceptorFn = (request, next) =>
  next(request.context.get(BACKGROUND) ? request.clone({ setHeaders: { 'X-Kiwibi-Background': '1' } }) : request);
