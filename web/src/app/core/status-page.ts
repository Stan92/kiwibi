import { httpResource } from '@angular/common/http';
import { Injectable, computed, effect } from '@angular/core';
import { forgetChoice, readChoice, saveChoice } from './storage';

/**
 * L'adresse de la page d'état publique, si cette installation en a une. Gardée dans ce navigateur : c'est quand le
 * serveur ne répond plus qu'on en a besoin.
 */
@Injectable({ providedIn: 'root' })
export class StatusPage {
  private readonly answer = httpResource<{ statusUrl: string | null }>(() => '/api/auth/options');
  private readonly known = readChoice('status-page');

  readonly url = computed(() => (this.answer.hasValue() ? this.answer.value().statusUrl : this.known));

  constructor() {
    effect(() => {
      if (!this.answer.hasValue()) return;
      const url = this.answer.value().statusUrl;
      if (url) saveChoice('status-page', url);
      else forgetChoice('status-page');
    });
  }
}
