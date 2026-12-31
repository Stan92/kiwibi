import { Component, input } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { TrailItem } from '../../core/scenario-runs';
import { mark } from '../../core/translation';

export const markIcons: Record<TrailItem['mark'], string> = { ok: 'bi-check-circle-fill', no: 'bi-x-circle-fill', wait: 'bi-hourglass-split', idle: 'bi-circle' };
/** Pour qui n'a pas les icônes. Des clés. */
const markNames: Record<TrailItem['mark'], string> = { ok: mark('Bon :'), no: mark('Pas bon :'), wait: mark('En attente :'), idle: mark('Pas atteint :') };

/** Un récit, ligne par ligne : bon, pas bon, ou pas atteint. */
@Component({
  selector: 'kiwibi-trail',
  imports: [TranslatePipe],
  template: `
    <ol class="kb-trail">
      @for (one of items(); track $index) {
        <li>
          <i class="bi kb-mark" [class]="one.mark + ' ' + icons[one.mark]" aria-hidden="true"></i>
          <div>
            <strong><span class="visually-hidden">{{ names[one.mark] | translate }} </span>{{ one.title }}</strong>
            @if (one.detail) { <small>{{ one.detail }}</small> }
          </div>
        </li>
      }
    </ol>
  `,
})
export class Trail {
  readonly items = input.required<TrailItem[]>();
  protected readonly icons = markIcons;
  protected readonly names = markNames;
}
