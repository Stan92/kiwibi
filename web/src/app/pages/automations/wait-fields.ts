import { Component, linkedSignal, model } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { delayText } from '../../core/alerts';
import { maxWait } from '../../core/scenarios';

const usual = [1, 5, 10, 30, 60];

/** Une attente : une durée courante d'un appui, ou une autre. */
@Component({
  selector: 'kiwibi-wait-fields',
  host: { class: 'kb-fields' },
  imports: [TranslatePipe],
  template: `
    <div>
      <div class="form-label" id="wait-how">{{ 'Combien de temps ?' | translate }}</div>
      <div class="kb-segments" role="group" aria-labelledby="wait-how">
        @for (one of usual; track one) {
          <button type="button" class="btn btn-plain" [class.active]="!other() && one === minutes()" [attr.aria-pressed]="!other() && one === minutes()" (click)="choose(one)">{{ delayText(one) }}</button>
        }
        <button type="button" class="btn btn-plain" [class.active]="other()" [attr.aria-pressed]="other()" (click)="other.set(true)">{{ 'Autre…' | translate }}</button>
      </div>
    </div>
    @if (other()) {
      <div>
        <label class="form-label" for="wait-minutes">{{ 'Durée (minutes)' | translate }}</label>
        <input #field id="wait-minutes" type="number" min="1" [max]="max" class="form-control kb-short" [value]="minutes() || ''" (input)="minutes.set(+field.value || 0)" />
        @if (minutes() > max) { <div class="form-text kb-warning">{{ '24 heures au plus.' | translate }}</div> }
      </div>
    }
    <p class="kb-hint mb-0"><i class="bi bi-arrow-repeat" aria-hidden="true"></i><span>{{ "Si le déclencheur revient pendant ce temps, l'attente repart de zéro : une lampe ne s'éteint pas sur une personne présente." | translate }}</span></p>
    <p class="form-text m-0">{{ "Une attente commencée va au bout, même si vous modifiez le scénario ou mettez tout en pause. « Automatismes » la montre, avec un bouton pour l'arrêter." | translate }}</p>
  `,
})
export class WaitFields {
  readonly minutes = model.required<number>();
  protected readonly usual = usual;
  protected readonly max = maxWait;
  protected readonly delayText = delayText;
  /** « Autre » reste ouvert, même quand la durée tapée passe par une durée courante. */
  protected readonly other = linkedSignal<number, boolean>({ source: this.minutes, computation: (minutes, before) => before?.value || !usual.includes(minutes) });

  protected choose(minutes: number): void {
    this.minutes.set(minutes);
    this.other.set(false);
  }
}
