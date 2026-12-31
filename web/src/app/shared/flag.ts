import { Component, input } from '@angular/core';
import { Language } from '../core/language';

/** Le drapeau d'une langue, dessiné : Windows n'affiche pas les drapeaux en emoji. */
@Component({
  selector: 'kiwibi-flag',
  host: { class: 'kb-flag', 'aria-hidden': 'true' },
  template: `
    <svg viewBox="0 0 30 20" width="24" height="16" focusable="false">
      @if (language() === 'fr') {
        <rect width="10" height="20" class="fr-blue" />
        <rect x="10" width="10" height="20" class="white" />
        <rect x="20" width="10" height="20" class="fr-red" />
      } @else {
        <rect width="30" height="20" class="white" />
        @for (stripe of stripes; track stripe) {
          <rect [attr.y]="stripe * 20 / 13" width="30" [attr.height]="20 / 13" class="us-red" />
        }
        <rect width="12" [attr.height]="140 / 13" class="us-blue" />
        @for (star of stars; track $index) {
          <circle [attr.cx]="star[0]" [attr.cy]="star[1]" r="0.55" class="white" />
        }
      }
    </svg>
  `,
})
export class Flag {
  readonly language = input.required<Language>();

  /** Les bandes rouges : une sur deux, en commençant par la première. */
  protected readonly stripes = [0, 2, 4, 6, 8, 10, 12];
  /** Quelques étoiles : à cette taille, les cinquante ne se distinguent pas. */
  protected readonly stars = [1.5, 4.5, 7.5, 10.5].flatMap((x) => [1.6, 4.4, 7.2, 10].map((y) => [x, y]));
}
