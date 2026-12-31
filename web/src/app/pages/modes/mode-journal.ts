import { httpResource } from '@angular/common/http';
import { Component, computed, input, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { dateTime } from '../../core/format';
import { latest } from '../../core/latest';
import { Page } from '../../core/models';
import { ModeChange, modeName, modeOf, originText } from '../../core/modes';
import { refreshOnChange, reloader } from '../../core/refresh';
import { Pager } from '../../shared/pager';

/** Les changements de mode d'un lieu, du plus récent au plus ancien. */
@Component({
  selector: 'kiwibi-mode-journal',
  imports: [Pager, TranslatePipe],
  template: `
    @if (page(); as found) {
      <ul class="kb-rows">
        @for (row of rows(); track row.at) {
          <li>
            <i class="bi text-secondary" [class]="row.icon" aria-hidden="true"></i>
            <div class="what"><strong>{{ row.name }}</strong><div class="small text-secondary">{{ row.when }}</div></div>
          </li>
        } @empty {
          <li class="text-secondary">{{ "Le mode n'a jamais changé." | translate }}</li>
        }
      </ul>
      <kiwibi-pager [label]="'changements' | translate" [current]="found.number" [total]="found.total" [size]="found.size" (choose)="number.set($event)" />
    } @else if (resource.error()) {
      <p class="card-body mb-0" role="alert">{{ "Le journal n'a pas pu être lu." | translate }}</p>
    }
  `,
})
export class ModeJournal {
  readonly place = input.required<string>();
  protected readonly number = signal(1);
  protected readonly resource = httpResource<Page<ModeChange>>(() => ({ url: `/api/modes/${this.place()}/changes`, params: { page: this.number() } }));
  protected readonly page = latest(this.resource, this.place);
  protected readonly rows = computed(() => (this.page()?.items ?? []).map(({ at, to, origin, by }) =>
    ({ at, icon: modeOf(to).icon, name: modeName(to), when: `${dateTime(at)} · ${originText(origin, by)}` })));

  constructor() {
    refreshOnChange(reloader(this.resource), 1000);
  }
}
