import { httpResource } from '@angular/common/http';
import { Component, computed, input } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { errorMessage } from '../../core/errors';
import { ScenarioTrial, trialStory } from '../../core/scenario-runs';
import { Names, ScenarioDraft } from '../../core/scenarios';
import { SunNote } from '../../shared/sun-note';
import { Trail } from './trail';

/** « Si cela arrivait maintenant » : la réponse d'abord, puis chaque étape. Rien n'est envoyé. */
@Component({
  selector: 'kiwibi-scenario-trial',
  host: { class: 'kb-fields' },
  imports: [SunNote, Trail, TranslatePipe],
  template: `
    @if (story(); as told) {
      <div class="kb-verdict" [class.ok]="told.leaves" role="status">
        <i class="bi" [class]="told.leaves ? 'bi-check-circle' : 'bi-slash-circle'" aria-hidden="true"></i>
        <span><strong>{{ told.title }}</strong>{{ told.reason }}</span>
      </div>
      <kiwibi-trail [items]="told.items" />
      @if (dark()) {
        <kiwibi-sun-note [place]="place()" [timeZone]="draft().only!.timeZone" />
      }
      <p class="kb-hint mb-0">
        <i class="bi bi-shield-check" aria-hidden="true"></i>
        <span><strong>{{ "Rien n'a été envoyé." | translate }}</strong> {{ "Aucun appareil n'a bougé, personne n'a été prévenu." | translate }}</span>
      </p>
    } @else if (failure(); as reason) {
      <p class="kb-alert mb-0" role="alert">{{ reason }}</p>
    } @else {
      <p class="text-secondary mb-0" role="status">{{ 'Un instant…' | translate }}</p>
    }
  `,
})
export class ScenarioTrialPanel {
  readonly draft = input.required<ScenarioDraft>();
  readonly names = input.required<Names>();
  readonly place = input.required<string>();

  private readonly resource = httpResource<ScenarioTrial>(() => ({ url: '/api/scenarios/try', method: 'POST', body: this.draft() }));
  protected readonly story = computed(() => (this.resource.hasValue() ? trialStory(this.resource.value(), this.draft(), this.names()) : null));
  protected readonly failure = computed(() => (this.resource.error() ? errorMessage(this.resource.error()) : null));
  /** C'est la nuit qui manque : dire quand elle vient. */
  protected readonly dark = computed(() => this.resource.hasValue() && this.resource.value().gates.some((gate) => gate.kind === 'night' && !gate.met));
}
