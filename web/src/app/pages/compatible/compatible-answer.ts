import { Component, computed, input } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { Answer, answers } from '../../core/compatible';

/** « Essayé », « Devrait marcher »… : toujours un dessin et des mots, jamais la couleur seule. */
@Component({
  selector: 'kiwibi-answer',
  imports: [TranslatePipe],
  template: `<span class="kb-works" [class]="shown().tone"><i class="bi" [class]="shown().icon" aria-hidden="true"></i>{{ shown().name | translate }}</span>`,
})
export class CompatibleAnswer {
  readonly answer = input.required<Answer>();
  protected readonly shown = computed(() => answers[this.answer()]);
}
