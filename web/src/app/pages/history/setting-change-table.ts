import { Component, computed, input } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { dateTime } from '../../core/format';
import { SettingChange } from './history';

const originIcons: Record<SettingChange['origin'], string> = { person: 'bi-person', assistant: 'bi-stars', assistance: 'bi-headset', kiwibi: 'bi-gear' };

/** Des lignes de l'historique des réglages : la page « Historique » et le journal d'un appareil. */
@Component({
  selector: 'kiwibi-setting-change-table',
  imports: [TranslatePipe],
  template: `
    <div class="table-responsive">
      <table class="table table-striped table-hover kb-table">
        <thead>
          <tr>
            <th scope="col">{{ 'Changement' | translate }}</th>
            <th scope="col" class="d-none d-md-table-cell">{{ 'Par' | translate }}</th>
            <th scope="col" class="d-none d-md-table-cell">{{ 'Date' | translate }}</th>
          </tr>
        </thead>
        <tbody>
          @for (row of rows(); track row.id) {
            <tr>
              <td>
                @if (named()) {
                  <div class="small text-secondary">{{ row.actionName }} · {{ row.subjectName }}</div>
                  <strong class="text-break">{{ row.targetName || row.subjectName }}</strong>
                } @else {
                  <strong>{{ row.actionName }}</strong>
                }
                @if (row.changes.length) {
                  <ul class="small mb-0 ps-3">
                    @for (line of row.changes; track $index) {
                      <li class="text-break">{{ line }}</li>
                    }
                  </ul>
                }
                <div class="d-md-none small text-secondary">
                  <i class="bi me-1" [class]="row.icon" aria-hidden="true"></i>{{ row.author }} · {{ row.when }}
                </div>
              </td>
              <td class="d-none d-md-table-cell">
                <i class="bi me-1" [class]="row.icon" aria-hidden="true"></i><span class="text-break">{{ row.author }}</span>
              </td>
              <td class="d-none d-md-table-cell text-nowrap">{{ row.when }}</td>
            </tr>
          }
        </tbody>
      </table>
    </div>
  `,
})
export class SettingChangeTable {
  readonly changes = input.required<SettingChange[]>();
  /** Faux dans le journal d'un appareil : on sait déjà de quoi il s'agit. */
  readonly named = input(true);
  protected readonly rows = computed(() => this.changes().map((c) => ({ ...c, when: dateTime(c.at), icon: originIcons[c.origin] })));
}
