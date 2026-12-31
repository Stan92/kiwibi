import { httpResource } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { DeviceEvent, Page } from './models';
import { refreshOnChange } from './refresh';
import { Session } from './session';
import { readChoice, saveChoice } from './storage';

/**
 * Le nombre d'événements arrivés depuis la dernière ouverture du volet « Événements », pour la cloche de la barre.
 * Le moment de cette ouverture est gardé dans ce navigateur, pour chaque personne.
 */
@Injectable()
export class UnseenEvents {
  private readonly session = inject(Session);
  private readonly key = computed(() => `events-seen.${this.session.profile()?.id ?? ''}`);
  private readonly seen = signal<string | null>(null);

  private readonly resource = httpResource<Page<DeviceEvent>>(() => {
    const seen = this.seen();
    return this.session.profile() && seen ? { url: '/api/events', params: { from: seen, size: 1 } } : undefined;
  });
  /** Zéro tant que rien n'est lu. */
  readonly count = computed(() => (this.resource.hasValue() ? this.resource.value().total : 0));

  constructor() {
    // Une première visite part de maintenant : tout l'historique n'est pas « nouveau ».
    const key = this.key();
    let seen = readChoice(key);
    if (!seen) {
      seen = new Date().toISOString();
      saveChoice(key, seen);
    }
    this.seen.set(seen);
    refreshOnChange(() => this.resource.reload(), 5000);
  }

  /** Le volet est ouvert : tout ce qui est arrivé jusqu'ici est vu. */
  markSeen(): void {
    const now = new Date().toISOString();
    saveChoice(this.key(), now);
    this.seen.set(now);
  }
}
