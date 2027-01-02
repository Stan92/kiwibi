import { Component, computed, input, model } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { t } from '../core/translation';
import { Pick } from './pick';

export type FileFormat = 'excel' | 'pdf' | 'csv';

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
    }
  `,
})
export class FileFormatPick {
  readonly label = input.required<string>();
  readonly value = model<FileFormat | null>('excel');
  protected readonly formats = computed(() => [{ key: 'excel' as const, name: 'Excel' }, { key: 'pdf' as const, name: t('Rapport PDF') }, { key: 'csv' as const, name: 'CSV' }]);
}
