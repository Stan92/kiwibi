import { Component, computed, inject, input } from '@angular/core';
import { Folded } from '../core/folded';
import { t } from '../core/translation';

/** Le chevron sous le nom d'une carte : cache ou montre ses objets. Replié, il dit encore ce qui reste à ranger. */
@Component({
  selector: 'kiwibi-fold',
  host: { class: 'd-block' },
  template: `
    <button type="button" class="kb-objects" [attr.aria-expanded]="!shut()" [attr.aria-label]="name() + ' : ' + text()" (click)="folded.toggle(device())">
      <i class="bi bi-chevron-down" aria-hidden="true"></i>{{ text() }}
    </button>
  `,
})
export class Fold {
  protected readonly folded = inject(Folded);
  readonly device = input.required<string>();
  readonly name = input.required<string>();
  readonly count = input.required<number>();
  /** Combien n'ont pas de pièce, si la page sert à les ranger. */
  readonly left = input(0);

  protected readonly shut = computed(() => this.folded.has(this.device()));
  protected readonly text = computed(() => {
    const objects = this.count() === 1 ? t('1 objet') : t('{{count}} objets', { count: this.count() });
    return this.shut() && this.left() ? t('{{objects}}, dont {{count}} sans affectation', { objects, count: this.left() }) : objects;
  });
}
