import { Component, computed, input } from '@angular/core';
import { swatches } from '../core/elements';
import { t } from '../core/translation';

/** Une couleur en pastille, nommée pour les lecteurs d'écran : « Bleu », ou son code si elle n'a pas de nom. */
@Component({
  selector: 'kiwibi-swatch',
  template: `<span class="kb-dot" role="img" [attr.aria-label]="name()" [attr.title]="name()" [style.background-color]="'#' + color()"></span>`,
})
export class Swatch {
  /** Six chiffres hexadécimaux, sans « # ». */
  readonly color = input.required<string>();
  protected readonly name = computed(() => {
    const known = swatches.find((s) => s.color === this.color());
    return known ? t(known.name) : `#${this.color()}`;
  });
}
