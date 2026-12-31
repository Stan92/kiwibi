import { HttpClient } from '@angular/common/http';
import { Component, computed, effect, inject } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { Assistant } from '../../core/assistant';
import { language } from '../../core/locale';
import { Session } from '../../core/session';
import { Outcome, Sending } from './sending';
import { t } from '../../core/translation';
import { TranslatePipe } from '@ngx-translate/core';

/** Comment l'assistant s'adresse à la personne connectée. */
@Component({
  selector: 'kiwibi-assistant-tone',
  imports: [Outcome, ReactiveFormsModule, TranslatePipe],
  host: { class: 'card', role: 'region', 'aria-labelledby': 'assistant-tone-title' },
  template: `
    <div class="card-header kb-head"><h2 class="h3 mb-0" id="assistant-tone-title">{{ 'Assistant' | translate }}</h2></div>
    <form class="card-body pt-0" [formGroup]="form" (ngSubmit)="save()">
      <!-- Le tutoiement n'existe qu'en français. -->
      @if (language() === 'fr') {
      <fieldset class="mb-3">
        <legend class="form-label fs-6">{{ "L'assistant s'adresse à vous" | translate }}</legend>
        <div class="form-check">
          <input type="radio" class="form-check-input" id="tone-formal" formControlName="informal" [value]="false" />
          <label class="form-check-label" for="tone-formal">{{ 'En vous vouvoyant' | translate }}</label>
        </div>
        <div class="form-check">
          <input type="radio" class="form-check-input" id="tone-informal" formControlName="informal" [value]="true" />
          <label class="form-check-label" for="tone-informal">{{ 'En vous tutoyant' | translate }}</label>
        </div>
        <div class="form-text">{{ 'Ce choix ne vaut que pour vous.' | translate }}</div>
      </fieldset>
      }
      <!-- Seul un administrateur se voit proposer des commandes. -->
      @if (session.canManage()) {
        <div class="form-check mb-3">
          <input type="checkbox" class="form-check-input" id="auto-send" formControlName="autoSend" aria-describedby="auto-send-help" />
          <label class="form-check-label" for="auto-send">{{ "Envoyer sans me demander les commandes que je demande à l'assistant" | translate }}</label>
          <div class="form-text" id="auto-send-help">
            @if (allowed()) {
              {{ "Seulement tout de suite, à un appareil en ligne et utilisable par l'assistant, et jamais une commande qui demande confirmation. Les règles, les programmations et les scénarios attendent toujours votre accord." | translate }}
            } @else {
              {{ 'Le super administrateur ne le permet pas dans ce compte.' | translate }}
            }
          </div>
        </div>
      }
      <kiwibi-outcome [error]="sending.error()" [done]="sending.done()" />
      <button type="submit" class="btn btn-primary" [disabled]="sending.busy()">{{ 'Enregistrer' | translate }}</button>
    </form>
  `,
})
export class AssistantTone {
  private readonly http = inject(HttpClient);
  private readonly assistant = inject(Assistant);
  protected readonly session = inject(Session);
  protected readonly language = language;
  protected readonly form = inject(NonNullableFormBuilder).group({ informal: false, autoSend: false });
  protected readonly sending = new Sending();
  protected readonly allowed = computed(() => !this.assistant.status.hasValue() || this.assistant.status.value().autoSendAllowed);

  constructor() {
    effect(() => {
      if (!this.assistant.status.hasValue()) return;
      const { informal, autoSend, autoSendAllowed } = this.assistant.status.value();
      this.form.setValue({ informal, autoSend });
      if (autoSendAllowed) this.form.controls.autoSend.enable();
      else this.form.controls.autoSend.disable();
    });
  }

  protected save(): Promise<void> {
    return this.sending.run(async () => {
      await firstValueFrom(this.http.put('/api/ai/choices', this.form.getRawValue()));
      this.assistant.status.reload();
    }, t('Choix enregistré.'));
  }
}
