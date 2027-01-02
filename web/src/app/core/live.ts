import { Injectable, effect, inject, signal, untracked } from '@angular/core';
import { LiveLink } from './live-link';
import { Session } from './session';

/**
 * La liaison en direct : le serveur annonce un changement, et les pages relisent ce qu'elles affichent.
 * Elle suit la session, et revient d'elle-même après une coupure.
 */
@Injectable({ providedIn: 'root' })
export class Live {
  private readonly session = inject(Session);
  private readonly link = new LiveLink('/api/live', (kind, id) => this.announce(kind, id), {
    accessTokenFactory: async () => (await this.session.token()) ?? '',
  });
  private pending: ReturnType<typeof setTimeout> | undefined;

  private readonly count = signal(0);
  /** Augmente à chaque changement, au plus une fois par seconde même si les mesures affluent. */
  readonly changes = this.count.asReadonly();
  /** Ce qui a changé au dernier « changes », par sorte ; null après une coupure : tout est à relire. Pour les longues listes. */
  last: ReadonlyMap<string, ReadonlySet<string>> | null = null;
  private coming: Map<string, Set<string>> | null = new Map();
  /** Faux pendant une coupure : ce qui est affiché peut être ancien. */
  readonly online = this.link.online;
  /** Augmente à chaque ouverture et reprise de la liaison. */
  readonly starts = this.link.starts;

  private readonly personal = signal<{ kind: string; id: string; count: number } | null>(null);
  /** Ce que le serveur annonce à cette seule personne : une réponse du support à sa demande. */
  readonly mine = this.personal.asReadonly();

  /** Ce que le serveur pousse à toutes les pages ouvertes (l'annonce de l'équipe). */
  on(name: string, handler: (...args: unknown[]) => void): void {
    this.link.on(name, handler);
  }

  constructor() {
    this.link.on('mine', (kind, id) =>
      this.personal.update((last) => ({ kind: String(kind), id: String(id), count: (last?.count ?? 0) + 1 })));
    effect(() => {
      this.session.profile(); // un autre utilisateur : une autre liaison
      untracked(() => void this.follow());
    });
  }

  private async follow(): Promise<void> {
    clearTimeout(this.pending);
    this.pending = undefined;
    await this.link.close();
    if (this.session.signedIn()) await this.link.open();
  }

  private announce(kind: unknown, id: unknown): void {
    if (typeof kind !== 'string') this.coming = null;
    else this.coming?.set(kind, (this.coming.get(kind) ?? new Set()).add(String(id)));
    this.pending ??= setTimeout(() => {
      this.pending = undefined;
      this.last = this.coming;
      this.coming = new Map();
      this.count.update((n) => n + 1);
    }, 1000);
  }
}
