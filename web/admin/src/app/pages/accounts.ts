import { httpResource } from '@angular/common/http';
import { liveRequest } from '../core/live';
import { Component, computed, inject, input, linkedSignal, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { errorMessage } from '@kiwibi/core/errors';
import { dateTime } from '@kiwibi/core/format';
import { latest } from '@kiwibi/core/latest';
import { Page } from '@kiwibi/core/models';
import { Band } from '@kiwibi/shared/band';
import { Pager } from '@kiwibi/shared/pager';
import { SearchBox } from '@kiwibi/shared/search-box';
import { mark, t } from '@kiwibi/core/translation';
import { TranslatePipe } from '@ngx-translate/core';
import { AccountKind, AccountOrder, AccountRow, firstStepText } from '../core/models';

/** Les comptes des clients, les plus récents d'abord, ou triés par appareils en ligne ou par appels à l'IA (?order=). */
@Component({
  imports: [Band, Pager, RouterLink, SearchBox, TranslatePipe],
  template: `
    <kiwibi-band [heading]="'Comptes clients' | translate" [home]="'Administration' | translate" />
    <div class="kb-content">
      @if (problem(); as message) {
        <div class="kb-alert" role="alert">
          <i class="bi bi-exclamation-triangle" aria-hidden="true"></i><span class="flex-grow-1">{{ message }}</span>
          <button type="button" class="btn btn-plain" (click)="accounts.reload()">{{ 'Réessayer' | translate }}</button>
        </div>
      }
      <section class="card" [attr.aria-label]="'Filtres' | translate">
        <div class="card-body kb-filters">
          <kiwibi-search [hint]="hint | translate" (search)="search.set($event)" />
          @if (sort() !== 'welcome') {
            <div class="kb-order">
              <label class="form-label" for="accounts-kind">{{ 'Type de compte' | translate }}</label>
              <select id="accounts-kind" class="form-select" [value]="type()" (change)="pick($any($event.target).value)">
                @for (k of kinds; track k.code) {
                  <option [value]="k.code" [selected]="k.code === type()">{{ k.name | translate }}</option>
                }
              </select>
            </div>
          }
          <div class="kb-order">
            <label class="form-label" for="accounts-order">{{ 'Trier par' | translate }}</label>
            <select id="accounts-order" class="form-select" [value]="sort()" (change)="choose($any($event.target).value)">
              @for (o of orders; track o.code) {
                <option [value]="o.code" [selected]="o.code === sort()">{{ o.name | translate }}</option>
              }
            </select>
          </div>
        </div>
      </section>
      <section class="card" [attr.aria-label]="'Liste des comptes' | translate">
        <div class="card-header kb-head"><h2 class="h3 mb-0">{{ 'Liste des comptes' | translate }}</h2></div>
        @if (list(); as found) {
          @if (rows().length) {
            <div class="table-responsive">
              <table class="table table-striped table-hover kb-table">
                <thead>
                  <tr>
                    <th scope="col">{{ 'Compte' | translate }}</th>
                    <th scope="col">{{ 'État' | translate }}</th>
                    <th scope="col">{{ 'Appareils en ligne' | translate }}</th>
                    <th scope="col">{{ 'Utilisateurs' | translate }}</th>
                    <th scope="col">{{ 'IA ce mois-ci' | translate }}</th>
                    <th scope="col">{{ 'Premier branchement' | translate }}</th>
                    <th scope="col">{{ 'Créé le' | translate }}</th>
                    <th scope="col">{{ 'Dernière activité' | translate }}</th>
                  </tr>
                </thead>
                <tbody>
                  @for (row of rows(); track row.id) {
                    <tr>
                      <td>
                        <a class="fw-semibold text-break" [routerLink]="['/accounts', row.id]">{{ row.name }}</a>
                        @if (row.kind === 'sandbox') {
                          <span class="badge text-bg-secondary ms-1">{{ 'Bac à sable' | translate }}</span>
                        } @else if (row.kind === 'demo') {
                          <span class="badge text-bg-secondary ms-1">{{ 'Démonstration' | translate }}</span>
                        }
                        @if (row.pinned) {
                          <span class="ms-1" role="img" [attr.title]="row.pinned" [attr.aria-label]="'Note épinglée : {{text}}' | translate: { text: row.pinned }">📌</span>
                        }
                        <div class="small text-secondary text-break">{{ row.owner ?? ('Sans super administrateur' | translate) }}</div>
                      </td>
                      <td [attr.data-label]="'État' | translate">
                        @if (row.suspendedAt) {
                          <span class="kb-state off">{{ '@account-suspended' | translate }}</span>
                        } @else {
                          <span class="kb-state">{{ 'Actif' | translate }}</span>
                        }
                      </td>
                      <td [attr.data-label]="'Appareils en ligne' | translate">
                        {{ '{{online}} sur {{total}}' | translate: { online: row.online, total: row.devices } }}
                      </td>
                      <td [attr.data-label]="'Utilisateurs' | translate">{{ row.users }}</td>
                      <td [attr.data-label]="'IA ce mois-ci' | translate">{{ row.aiCalls }}</td>
                      <td [attr.data-label]="'Premier branchement' | translate">
                        <span [class.text-secondary]="!!row.firstCardAt">{{ row.firstStep }}</span>
                      </td>
                      <td class="text-nowrap" [attr.data-label]="'Créé le' | translate">{{ row.created }}</td>
                      <td class="text-nowrap" [attr.data-label]="'Dernière activité' | translate">{{ row.last }}</td>
                    </tr>
                  }
                </tbody>
              </table>
            </div>
          } @else {
            <p class="card-body text-secondary mb-0">{{ search() ? ('Aucun compte ne correspond.' | translate) : ("Aucun compte pour l'instant." | translate) }}</p>
          }
          <kiwibi-pager [label]="'comptes' | translate" [current]="found.number" [total]="found.total" [size]="found.size" (choose)="page.set($event)" />
        } @else if (!problem()) {
          <p class="card-body text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
        }
      </section>
    </div>
  `,
})
export class Accounts {
  private readonly router = inject(Router);
  /** Dans l'adresse : les pavés du tableau de bord ouvrent la liste déjà triée. */
  readonly order = input<string>();
  protected readonly orders: readonly { code: AccountOrder; name: string }[] = [
    { code: 'recent', name: mark('Les plus récents') },
    { code: 'online', name: mark('Appareils en ligne') },
    { code: 'ai', name: mark("Appels à l'IA ce mois-ci") },
    { code: 'welcome', name: mark('À accompagner') },
  ];
  protected readonly sort = computed<AccountOrder>(() => this.orders.find((o) => o.code === this.order())?.code ?? 'recent');
  /** Dans l'adresse (« ?kind=sandbox ») ; les clients sans rien. « À accompagner » ne montre que des clients. */
  readonly kind = input<string>();
  protected readonly kinds: readonly { code: AccountKind; name: string }[] = [
    { code: 'customer', name: mark('Clients') },
    { code: 'demo', name: mark('Démonstration') },
    { code: 'sandbox', name: mark('Bac à sable') },
  ];
  protected readonly type = computed<AccountKind>(() => this.kinds.find((k) => k.code === this.kind())?.code ?? 'customer');
  /** Une apostrophe : la clé est ici, plus simple que dans le modèle. */
  protected readonly hint = mark("Nom du compte, nom ou adresse d'un utilisateur");
  protected readonly search = signal('');
  /** Une nouvelle recherche, ou un autre ordre, ramène à la première page. */
  protected readonly page = linkedSignal({ source: () => [this.search(), this.sort(), this.type()], computation: () => 1 });
  protected readonly accounts = httpResource<Page<AccountRow>>(liveRequest(() => ({
    url: '/api/accounts',
    params: {
      page: this.page(), order: this.sort(),
      ...(this.type() !== 'customer' && this.sort() !== 'welcome' && { kind: this.type() }),
      ...(this.search() && { search: this.search() }),
    },
  })));
  protected readonly list = latest(this.accounts);
  protected readonly rows = computed(() =>
    (this.list()?.items ?? []).map((a) => ({
      ...a,
      created: dateTime(a.createdAt),
      firstStep: firstStepText(a),
      last: a.lastActivityAt ? dateTime(a.lastActivityAt) : t('Aucune'),
    })),
  );
  protected choose(order: AccountOrder): void {
    void this.router.navigate([], { queryParams: { order: order === 'recent' ? null : order }, queryParamsHandling: 'merge', replaceUrl: true });
  }
  protected pick(kind: AccountKind): void {
    void this.router.navigate([], { queryParams: { kind: kind === 'customer' ? null : kind }, queryParamsHandling: 'merge', replaceUrl: true });
  }

  protected readonly problem = computed(() => {
    const error = this.accounts.error();
    return error ? errorMessage(error) : null;
  });
}
