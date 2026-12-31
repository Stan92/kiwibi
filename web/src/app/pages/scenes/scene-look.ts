import { Component, computed, input } from '@angular/core';
import { isLight } from '../../core/elements';
import { DeviceKind } from '../../core/models';
import { Look } from '../../core/scenes';

/** Le rond d'une ligne : la couleur que l'ampoule donnera, ou la vignette de l'appareil. */
@Component({
  selector: 'kiwibi-scene-look',
  template: `
    @let one = look();
    @if (one.light !== undefined) {
      <span class="kb-bulb" [class.lit]="one.light" [class.on-dark]="dark()" [style.background-color]="one.light ? '#' + one.light : null" aria-hidden="true">
        <i class="bi" [class]="one.light ? 'bi-lightbulb-fill' : 'bi-lightbulb'"></i>
      </span>
    } @else {
      <span class="kb-kind {{ kind()?.color ?? 'other' }}" aria-hidden="true"><i class="bi" [class]="kind()?.icon ?? 'bi-sliders'"></i></span>
    }
  `,
})
export class SceneLook {
  readonly look = input.required<Look>();
  readonly kind = input<DeviceKind | null>(null);
  protected readonly dark = computed(() => !!this.look().light && !isLight(this.look().light!));
}
