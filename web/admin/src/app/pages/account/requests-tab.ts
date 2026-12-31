import { httpResource } from '@angular/common/http';
import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { dateTime } from '@kiwibi/core/format';
import { latest } from '@kiwibi/core/latest';
import { Page } from '@kiwibi/core/models';
import { Pager } from '@kiwibi/shared/pager';
import { t } from '@kiwibi/core/translation';
import { RequestView, supportNames } from '../../core/models';
import { liveRequest } from '../../core/live';
import { TranslatePipe } from '@ngx-translate/core';
import { AccountSupport } from './account-support';

/** Les demandes faites à Kiwibi pour ce compte, les plus récentes d'abord, avec leur résultat. */
@Component({
  selector: 'kiwibi-requests-tab',
  imports: [Pager, TranslatePipe],
  template: `
    <section class="card" [attr.aria-label]="'Demandes' | translate">
      @if (list(); as found) {
        @if (rows().length) {
          <div class="table-responsive">
            <table class="table table-striped kb-table">
              <thead><tr><th scope="col">{{ 'Date' | translate }}</th><th scope="col">{{ 'Demande' | translate }}</th><th scope="col">{{ 'Par' | translate }}</th><th scope="col">{{ 'Résultat' | translate }}</th></tr></thead>
              <tbody>
                @for (r of rows(); track r.id) {
                  <tr>
                    <td class="text-nowrap" [attr.data-label]="'Date' | translate">{{ r.when }}</td>
                    <td>
                      <strong>{{ r.name }}</strong>
                      @if (r.user) {<div class="small text-secondary text-break">{{ r.user }}</div>}
                      @if (r.reason) {<div class="small text-break">{{ 'Motif : {{reason}}' | translate: { reason: r.reason } }}</div>}
                    </td>
                    <td class="text-break" [attr.data-label]="'Par' | translate">{{ r.operator }}</td>
                    <td [attr.data-label]="'Résultat' | translate">
                      @switch (r.outcome) {
                        @case ('done') { <span class="kb-state">{{ 'Fait' | translate }}</span> }
                        @case (null) { <span class="text-secondary"><span class="spinner-border spinner-border-sm me-2" aria-hidden="true"></span>{{ '@request-pending' | translate }}</span> }
                        @default { <span class="kb-state off">{{ r.outcome === 'refused' ? ('Refusé' | translate) : ('Échec' | translate) }}</span><div class="small text-break">{{ r.error }}</div> }
                      }
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        } @else {
          <p class="card-body text-secondary mb-0">{{ 'Aucune demande pour ce compte.' | translate }}</p>
        }
        <kiwibi-pager [label]="'demandes' | translate" [current]="found.number" [total]="found.total" [size]="found.size" (choose)="page.set($event)" />
      } @else {
        <p class="card-body text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
      }
    </section>
  `,
})
export class RequestsTab {
  private readonly support = inject(AccountSupport);

  readonly accountId = input.required<string>();
  protected readonly page = signal(1);
  private readonly resource = httpResource<Page<RequestView>>(liveRequest(() => ({
    url: `/api/accounts/${this.accountId()}/requests`, params: { page: this.page() },
  }), () => this.accountId()));
  protected readonly list = latest(this.resource, () => this.accountId());
  protected readonly rows = computed(() =>
    (this.list()?.items ?? []).map((r) => ({ ...r, when: dateTime(r.at), name: t(supportNames[r.kind]) })));

  constructor() {
    // Une demande déposée d'ici apparaît tout de suite, sans attendre que Kiwibi l'ait faite.
    effect(() => {
      if (this.support.asked()) untracked(() => this.resource.reload());
    });
  }
}
