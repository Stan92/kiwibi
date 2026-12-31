import { Component, input } from '@angular/core';

/**
 * Ce qu'affiche une liste encore vide : une icône, un titre, une phrase qui dit à quoi elle sert, puis ce que la page
 * y met (exemples, bouton).
 */
@Component({
  selector: 'kiwibi-empty',
  host: { class: 'kb-empty' },
  template: `
    <span class="kb-empty-icon" aria-hidden="true"><i class="bi" [class]="icon()"></i></span>
    <h3 class="h5">{{ heading() }}</h3>
    <p>{{ text() }}</p>
    <ng-content />
  `,
})
export class EmptyState {
  readonly icon = input.required<string>();
  readonly heading = input.required<string>();
  readonly text = input.required<string>();
}
