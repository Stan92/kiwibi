import { Component, computed, input } from '@angular/core';
import { dateTime } from '@kiwibi/core/format';
import { t } from '@kiwibi/core/translation';
import { TranslatePipe } from '@ngx-translate/core';
import { ActionView, actionDetail, actionNames } from '../core/models';

/** Des lignes du journal, en tableau (en fiches sur téléphone). */
@Component({
  selector: 'kiwibi-action-list',
  imports: [TranslatePipe],
  template: `
    <div class="table-responsive">
      <table class="table table-striped table-hover kb-table">
        <thead>
          <tr>
            <th scope="col">{{ 'Date' | translate }}</th>
            <th scope="col">{{ 'Action' | translate }}</th>
            <th scope="col">{{ 'Collaborateur' | translate }}</th>
            <th scope="col">{{ 'Détail' | translate }}</th>
            <th scope="col">{{ 'Adresse IP' | translate }}</th>
          </tr>
        </thead>
        <tbody>
          @for (row of rows(); track $index) {
            <tr>
              <td class="text-nowrap" [attr.data-label]="'Date' | translate">{{ row.when }}</td>
              <td [attr.data-label]="'Action' | translate"><strong>{{ row.name }}</strong></td>
              <td class="text-break" [attr.data-label]="'Collaborateur' | translate">{{ row.operator }}</td>
              <td class="text-break" [attr.data-label]="'Détail' | translate">{{ row.text || '—' }}</td>
              <td [attr.data-label]="'Adresse IP' | translate"><span class="kb-code text-break">{{ row.address ?? '—' }}</span></td>
            </tr>
          }
        </tbody>
      </table>
    </div>
  `,
})
export class ActionList {
  readonly actions = input.required<ActionView[]>();
  protected readonly rows = computed(() =>
    this.actions().map((a) => ({
      ...a,
      when: dateTime(a.at),
      name: a.kind in actionNames ? t(actionNames[a.kind]) : a.kind,
      // Sa propre adresse, déjà dans la colonne « Exploitant », n'est pas répétée.
      text: [a.target === a.operator ? null : a.target, actionDetail(a.detail)].filter(Boolean).join(' · '),
    })),
  );
}
