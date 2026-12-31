import { httpResource } from '@angular/common/http';
import { Component, input, linkedSignal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { latest } from '../../core/latest';
import { Page } from '../../core/models';
import { Pager } from '../../shared/pager';
import { SettingChange } from './history';
import { SettingChangeTable } from './setting-change-table';

/** Les réglages changés d'un appareil, dans son journal : administrateurs seulement. */
@Component({
  selector: 'kiwibi-device-settings',
  imports: [Pager, SettingChangeTable, TranslatePipe],
  template: `
    @if (list(); as page) {
      @if (page.total) {
        <kiwibi-setting-change-table [changes]="page.items" [named]="false" />
        <kiwibi-pager [label]="'changements' | translate" [current]="page.number" [total]="page.total" [size]="page.size" (choose)="number.set($event)" />
      } @else {
        <p class="card-body text-secondary mb-0">{{ 'Aucun réglage changé pour le moment.' | translate }}</p>
      }
    }
  `,
})
export class DeviceSettings {
  readonly device = input.required<string>();
  protected readonly number = linkedSignal({ source: this.device, computation: () => 1 });
  private readonly changes = httpResource<Page<SettingChange>>(() => ({
    url: '/api/history', params: { target: this.device(), page: this.number() },
  }));
  protected readonly list = latest(this.changes, this.device);
}
