import { Component, inject, input, model } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { HouseMode, ModeTarget, Modes, houseModes } from '../../core/modes';

/** Un lieu qui se sert des modes de la maison, et l'un des quatre : ce qui déclenche un scénario, ou ce qu'il change. */
@Component({
  selector: 'kiwibi-mode-fields',
  imports: [TranslatePipe],
  template: `
    @if (modes.used().length > 1) {
      <div>
        <label class="form-label" [for]="prefix() + '-place'">{{ 'Lieu' | translate }}</label>
        <select #place [id]="prefix() + '-place'" class="form-select" (change)="target.set({ placeId: place.value, mode: target().mode })">
          @for (one of modes.used(); track one.placeId) {
            <option [value]="one.placeId" [selected]="one.placeId === target().placeId">{{ one.placeName }}</option>
          }
        </select>
      </div>
    }
    <div>
      <div class="form-label" [id]="prefix() + '-mode'">{{ label() }}</div>
      <div class="kb-modes" role="group" [attr.aria-labelledby]="prefix() + '-mode'">
        @for (one of houseModes; track one.code) {
          <button type="button" [class.on]="target().mode === one.code" [attr.aria-pressed]="target().mode === one.code" (click)="choose(one.code)">
            <i class="bi" [class]="one.icon" aria-hidden="true"></i>{{ one.name | translate }}
          </button>
        }
      </div>
    </div>
  `,
  host: { class: 'kb-fields' },
})
export class ModeFields {
  readonly target = model.required<ModeTarget>();
  readonly prefix = input.required<string>();
  readonly label = input.required<string>();
  protected readonly modes = inject(Modes);
  protected readonly houseModes = houseModes;

  protected choose(mode: HouseMode): void {
    this.target.set({ placeId: this.target().placeId, mode });
  }
}
