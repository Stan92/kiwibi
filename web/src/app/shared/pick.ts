import { Component, computed, input, model } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';

let next = 0;

/** Une question à une seule réponse : des boutons, et une liste seulement s'il y a trop de réponses pour les voir toutes. */
@Component({
  selector: 'kiwibi-pick',
  imports: [TranslatePipe],
  template: `
    @if (choices().length > most) {
      <label class="form-label" [for]="fieldId">{{ label() }}</label>
      <select #list [id]="fieldId" class="form-select" (change)="value.set(choices()[+list.value].key)">
        @if (missing()) {
          <option value="" selected disabled>{{ 'Choisissez' | translate }}</option>
        }
        @for (one of choices(); track one.key; let i = $index) {
          <option [value]="i" [selected]="one.key === value()">{{ one.name }}</option>
        }
      </select>
    } @else {
      <div class="form-label" [id]="fieldId">{{ label() }}</div>
      <div class="kb-chips" role="group" [attr.aria-labelledby]="fieldId">
        @for (one of choices(); track one.key) {
          <button type="button" class="btn btn-plain text-break" [class.active]="one.key === value()" [attr.aria-pressed]="one.key === value()" (click)="value.set(one.key)">{{ one.name }}</button>
        }
      </div>
    }
  `,
})
export class Pick<T extends string | number> {
  readonly label = input.required<string>();
  readonly choices = input.required<readonly { key: T; name: string }[]>();
  readonly value = model.required<T | null>();

  protected readonly most = 8;
  protected readonly fieldId = `pick-${next++}`;
  protected readonly missing = computed(() => !this.choices().some((one) => one.key === this.value()));
}
