import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { errorMessage } from '../../core/errors';
import { Options } from '../../core/options';
import { Push } from '../../core/push';
import { mark } from '../../core/translation';

export type Topic = 'alerts' | 'automations' | 'trash' | 'integrations';

export interface NotificationChoice {
  topic: Topic;
  email: boolean;
  push: boolean;
  /** Faux : cette catégorie ne part jamais sur un appareil. */
  offersPush: boolean;
}

export interface NotificationChoices {
  topics: NotificationChoice[];
  /** Ses appareils abonnés aux notifications. */
  devices: number;
}

/** Des clés : à traduire là où elles s'affichent. */
export const topicNames: Record<Topic, { name: string; about: string }> = {
  alerts: { name: mark('Alertes'), about: mark('Quand une règle d\'alerte se déclenche, et le résumé de fin d\'heures calmes.') },
  automations: { name: mark('Automatismes'), about: mark('Ce que font les scénarios et les commandes programmées.') },
  trash: { name: mark('Corbeille'), about: mark('Trois jours avant que des appareils soient effacés pour de bon.') },
  integrations: { name: mark('Intégrations'), about: mark('Quand un webhook se met en pause.') },
};

/**
 * Ce que la personne veut recevoir, catégorie par catégorie, par e-mail et sur ses appareils. Chaque interrupteur
 * s'enregistre aussitôt. Les e-mails du compte et de la sécurité partent toujours : ils ne sont pas ici.
 */
@Component({
  selector: 'kiwibi-notification-choices',
  imports: [TranslatePipe],
  host: { class: 'card', role: 'region', 'aria-labelledby': 'notification-choices-title' },
  styles: `
    .kb-topics { list-style: none; margin: 0; padding: 0; }
    .kb-topic { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: .5rem 1.5rem; padding: .75rem 0; }
    .kb-topic + .kb-topic { border-top: 1px solid var(--kb-border); }
    .kb-topic-text { flex: 1 1 16rem; min-width: 0; }
    .kb-topic-switches { display: flex; gap: 1.5rem; }
    .kb-topic-switches .form-check { display: flex; align-items: center; gap: .5rem; margin: 0; padding: 0; flex: 0 0 8.5rem; }
    .kb-topic-switches .form-check-input { float: none; margin: 0; }
    .kb-topic-only { flex: 0 0 8.5rem; }
  `,
  template: `
    <div class="card-header kb-head"><h2 class="h3 mb-0" id="notification-choices-title">{{ 'E-mails et notifications' | translate }}</h2></div>
    <div class="card-body pt-0">
      <p class="small text-secondary">
        {{ 'Choisissez ce que vous recevez. Les e-mails sur votre compte et sa sécurité partent toujours.' | translate }}
      </p>
      @if (resource.error()) {
        <p role="alert">
          {{ "Vos choix n'ont pas pu être lus." | translate }}
          <button type="button" class="btn btn-link p-0 align-baseline" (click)="resource.reload()">{{ 'Réessayer' | translate }}</button>
        </p>
      }
      @if (error(); as message) {
        <div class="kb-alert mb-3" role="alert"><i class="bi bi-exclamation-triangle" aria-hidden="true"></i>{{ message }}</div>
      }
      @if (resource.hasValue()) {
        <ul class="kb-topics">
          @for (choice of choices(); track choice.topic) {
            <li class="kb-topic">
              <div class="kb-topic-text">
                <div class="fw-semibold" [id]="'topic-' + choice.topic">{{ names[choice.topic].name | translate }}</div>
                <div class="small text-secondary">{{ names[choice.topic].about | translate }}</div>
              </div>
              <div class="kb-topic-switches" role="group" [attr.aria-labelledby]="'topic-' + choice.topic">
                <div class="form-check form-switch">
                  <input type="checkbox" role="switch" class="form-check-input" [id]="'topic-' + choice.topic + '-email'"
                         [checked]="choice.email" [disabled]="saving() === choice.topic"
                         (change)="choose(choice, { email: $any($event.target).checked })" />
                  <label class="form-check-label" [for]="'topic-' + choice.topic + '-email'">{{ 'E-mail' | translate }}</label>
                </div>
                @if (choice.offersPush) {
                  <div class="form-check form-switch">
                    <input type="checkbox" role="switch" class="form-check-input" [id]="'topic-' + choice.topic + '-push'"
                           [checked]="choice.push && devices() > 0" [disabled]="!devices() || saving() === choice.topic"
                           (change)="choose(choice, { push: $any($event.target).checked })" />
                    <label class="form-check-label" [for]="'topic-' + choice.topic + '-push'">{{ 'Téléphone' | translate }}</label>
                  </div>
                } @else {
                  <span class="kb-topic-only small text-secondary align-self-center">{{ 'E-mail seulement' | translate }}</span>
                }
              </div>
            </li>
          }
        </ul>
        @if (!options.mail()) {
          <p class="small text-secondary mb-0">{{ "L'envoi d'e-mails n'est pas réglé sur ce serveur : vos choix serviront quand il le sera." | translate }}</p>
        }
        @if (!devices()) {
          <p class="small text-secondary mb-0">{{ "Pour choisir « Téléphone », activez d'abord les notifications dans « Cet appareil »." | translate }}</p>
        }
      }
    </div>
  `,
})
export class NotificationChoicesCard {
  private readonly http = inject(HttpClient);
  private readonly push = inject(Push);
  protected readonly options = inject(Options);
  protected readonly names = topicNames;
  protected readonly resource = httpResource<NotificationChoices>(() => '/api/me/notifications');
  /** Ce qui est montré : la réponse du serveur, puis chaque interrupteur touché. */
  protected readonly choices = signal<NotificationChoice[]>([]);
  protected readonly devices = computed(() => this.resource.hasValue() ? this.resource.value().devices : 0);
  /** La catégorie en cours d'enregistrement. */
  protected readonly saving = signal<Topic | null>(null);
  protected readonly error = signal<string | null>(null);

  constructor() {
    effect(() => {
      if (this.resource.hasValue()) this.choices.set(this.resource.value().topics);
    });
    // Les notifications activées ou coupées sur cet appareil changent ce qui se choisit.
    let first = true;
    effect(() => {
      this.push.active();
      if (first) { first = false; return; }
      untracked(() => this.resource.reload());
    });
  }

  protected async choose(choice: NotificationChoice, change: Partial<Pick<NotificationChoice, 'email' | 'push'>>): Promise<void> {
    const next = { ...choice, ...change };
    this.error.set(null);
    this.saving.set(choice.topic);
    this.replace(next);
    try {
      await firstValueFrom(this.http.put(`/api/me/notifications/${choice.topic}`, { email: next.email, push: next.push }));
    } catch (error) {
      this.replace(choice);   // rien n'a changé : l'interrupteur revient où il était
      this.error.set(errorMessage(error));
    } finally {
      this.saving.set(null);
    }
  }

  private replace(choice: NotificationChoice): void {
    this.choices.update(all => all.map(c => c.topic === choice.topic ? choice : c));
  }
}
