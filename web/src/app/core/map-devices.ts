import { HttpClient, httpResource } from '@angular/common/http';
import { DestroyRef, Injectable, computed, effect, inject, linkedSignal, untracked } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { pageLanguage } from './language';
import { latest } from './latest';
import { Live } from './live';
import { MapDevice } from './models';
import { reloader } from './refresh';
import { Session } from './session';

/** Au plus une lecture par ce délai (en ms), même si les changements affluent. */
const interval = 3000;
/** Plus de changements à la fois : autant tout relire. Même nombre que le serveur. */
const maxIds = 200;

/**
 * Tous les appareils visibles, pour une carte. Lus une fois ; ensuite, seuls ceux qui ont changé le sont de nouveau : avec
 * des milliers d'appareils, tout relire à chaque changement occuperait la liaison sans arrêt. À fournir par la page.
 */
@Injectable()
export class MapDevices {
  private readonly http = inject(HttpClient);
  private readonly live = inject(Live);
  private readonly session = inject(Session);

  private readonly resource = httpResource<MapDevice[]>(() => (this.session.profile() ? '/api/map/things' : undefined));
  private readonly read = latest(this.resource, this.session.profile);
  private readonly known = linkedSignal(() => this.read());
  /** Null tant que rien n'est arrivé. */
  readonly all = this.known.asReadonly();
  readonly failed = computed(() => !!this.resource.error());
  readonly reload = reloader(this.resource);

  private watched: ReadonlySet<string> = new Set();
  /** Une mesure est arrivée, mais elle n'était pas à l'écran. */
  private readonly stale = new Set<string>();
  private readonly changed = new Set<string>();
  private everything = false;
  private later: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    // Ce qui a changé avant l'ouverture de la page est déjà dans la première lecture.
    let seen = untracked(this.live.changes);
    effect(() => {
      if (this.live.changes() === seen) return;
      seen = this.live.changes();
      untracked(() => this.note());
    });
    // Le nom d'un objet sans nom arrive du serveur déjà traduit.
    let shown = untracked(pageLanguage);
    effect(() => {
      const language = pageLanguage();
      if (language === shown) return;
      shown = language;
      untracked(this.reload);
    });
    inject(DestroyRef).onDestroy(() => clearTimeout(this.later));
  }

  /** Ceux dont les mesures sont à l'écran : celles des autres ne sont relues que lorsqu'ils y arrivent. */
  watch(ids: ReadonlySet<string>): void {
    this.watched = ids;
    for (const id of ids) if (this.stale.delete(id)) this.changed.add(id);
    this.plan();
  }

  private note(): void {
    const { last } = this.live;
    if (!last) this.everything = true;
    for (const id of last?.get('device') ?? []) this.changed.add(id);
    for (const id of last?.get('measure') ?? []) (this.watched.has(id) ? this.changed : this.stale).add(id);
    this.plan();
  }

  private plan(): void {
    if (this.everything || this.changed.size) this.later ??= setTimeout(() => void this.follow(), interval);
  }

  private async follow(): Promise<void> {
    this.later = undefined;
    const ids = [...this.changed];
    const whole = this.everything || ids.length > maxIds || this.resource.isLoading() || !this.known();
    this.changed.clear();
    if (whole) this.stale.clear();
    this.everything = false;
    if (whole) {
      this.reload();
      return;
    }
    const before = this.read();
    try {
      const fresh = await firstValueFrom(this.http.get<MapDevice[]>('/api/map/things', { params: { ids: ids.join(',') } }));
      // Tout a été relu entre-temps : cette réponse est la plus ancienne des deux.
      if (this.read() !== before) return;
      // Absent de la réponse : supprimé, ou rangé dans un lieu que cette personne ne voit pas.
      const gone = new Set(ids);
      this.known.update((all) => [...(all ?? []).filter((d) => !gone.has(d.id)), ...fresh]);
    } catch {
      // Au prochain changement : ce qui a été manqué n'est plus connu.
      this.everything = true;
    }
  }
}
