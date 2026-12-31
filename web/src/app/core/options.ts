import { httpResource } from '@angular/common/http';
import { Injectable, computed } from '@angular/core';

/**
 * Ce que cette installation de Kiwibi permet, relu par chaque page qui en a besoin. Tant que la réponse n'est pas là,
 * rien n'est proposé.
 */
@Injectable()
export class Options {
  private readonly answer = httpResource<{ registrationOpen: boolean; mail: boolean; form: string }>(() => '/api/auth/options');

  readonly registrationOpen = computed(() => this.answer.hasValue() && this.answer.value().registrationOpen);
  /** Faux si l'envoi d'e-mails n'est pas réglé. */
  readonly mail = computed(() => this.answer.hasValue() && this.answer.value().mail);
  /** Le ticket à rendre avec le formulaire d'inscription : sans lui, le serveur la refuse. */
  readonly form = computed(() => (this.answer.hasValue() ? this.answer.value().form : null));
}
