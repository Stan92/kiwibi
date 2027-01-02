import { Component, computed, input } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { HomeWidget, naturesIn } from '../../core/home-layout';

/** Ce que disent les couleurs des widgets : seulement celles que l'on voit. */
@Component({
  selector: 'kiwibi-board-legend',
  imports: [TranslatePipe],
  template: `
    @if (shown().length) {
      <ul class="kb-board-legend" [attr.aria-label]="'Couleurs des widgets' | translate">
        @for (one of shown(); track one.code) { <li [class]="one.code">{{ one.name | translate }}</li> }
      </ul>
    }
  `,
})
export class BoardLegend {
  readonly widgets = input.required<HomeWidget[]>();
  protected readonly shown = computed(() => naturesIn(this.widgets()));
}
