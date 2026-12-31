import { Component, input, model } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { HouseMode, houseModes } from '../core/modes';

/** Plusieurs modes de la maison à la fois : « seulement en Absent ou Vacances ». */
@Component({
  selector: 'kiwibi-mode-chips',
  imports: [TranslatePipe],
  template: `
    <div class="kb-chips" role="group" [attr.aria-label]="label()">
      @for (one of houseModes; track one.code) {
        <button type="button" class="btn btn-plain" [class.active]="chosen().includes(one.code)" [attr.aria-pressed]="chosen().includes(one.code)" (click)="toggle(one.code)">
          <i class="bi me-1" [class]="one.icon" aria-hidden="true"></i>{{ one.name | translate }}
        </button>
      }
    </div>
  `,
})
export class ModeChips {
  readonly chosen = model.required<HouseMode[]>();
  readonly label = input.required<string>();
  protected readonly houseModes = houseModes;

  protected toggle(mode: HouseMode): void {
    const chosen = this.chosen();
    this.chosen.set(houseModes.map((one) => one.code).filter((code) => (code === mode ? !chosen.includes(mode) : chosen.includes(code))));
  }
}
