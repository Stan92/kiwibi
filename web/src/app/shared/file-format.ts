import { booleanAttribute, Component, computed, input, model } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { t } from '../core/translation';
import { Pick } from './pick';

export type FileFormat = 'excel' | 'pdf' | 'csv' | 'json';

/** Le fichier de mesures voulu, et à quoi il sert. */
@Component({
  selector: 'kiwibi-file-format',
  imports: [Pick, TranslatePipe],
  template: `
    <kiwibi-pick [label]="label()" [choices]="formats()" [(value)]="value" />
    @switch (value()) {
      @case ('excel') { <p class="form-text mb-0">{{ 'Un tableau, avec chaque mesure sur une ligne.' | translate }}</p> }
      @case ('pdf') { <p class="form-text mb-0">{{ "Un rapport à lire ou à imprimer : l'essentiel, les courbes, et les dépassements des seuils de vos alertes." | translate }}</p> }
      @case ('csv') { <p class="form-text mb-0">{{ 'Pour un autre logiciel : une archive ZIP de deux fichiers.' | translate }}</p> }
      @case ('json') { <p class="form-text mb-0">{{ 'Pour un programme : une archive ZIP, aux noms de champs en anglais.' | translate }}</p> }
    }
  `,
})
export class FileFormatPick {
  readonly label = input.required<string>();
  readonly value = model<FileFormat | null>('excel');
  /** Le JSON aussi : pas dans un e-mail, où personne ne le lirait. */
  readonly json = input(false, { transform: booleanAttribute });
  protected readonly formats = computed(() => [
    { key: 'excel' as const, name: 'Excel' }, { key: 'pdf' as const, name: t('Rapport PDF') }, { key: 'csv' as const, name: 'CSV' },
    ...(this.json() ? [{ key: 'json' as const, name: 'JSON' }] : []),
  ]);
}
