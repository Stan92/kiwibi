import { HttpResourceRequest, httpResource } from '@angular/common/http';
import { Component, computed, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { errorMessage } from '@kiwibi/core/errors';
import { dateTime } from '@kiwibi/core/format';
import { HelpSubject, helpStates, helpSubjects } from '@kiwibi/core/help';
import { latest } from '@kiwibi/core/latest';
import { Page } from '@kiwibi/core/models';
import { mark, t } from '@kiwibi/core/translation';
import { Pager } from '@kiwibi/shared/pager';
import { TranslatePipe } from '@ngx-translate/core';
import { liveRequest } from '../../core/live';
import { HelpRow } from '../../core/models';

export type HelpFilter = 'open' | 'waiting' | 'answered' | 'closed' | 'all';

const filters: { code: HelpFilter; name: string }[] = [
  { code: 'open', name: mark('Ouvertes') }, { code: 'waiting', name: mark('En attente de réponse') },
  { code: 'answered', name: mark('Répondu') }, { code: 'closed', name: mark('Fermées') }, { code: 'all', name: mark('Toutes les demandes') },
];

/** Les demandes d'aide des clients : celles qui attendent le plus longtemps d'abord. Seule ou dans la fiche d'un compte. */
@Component({
  selector: 'kiwibi-help-list',
  imports: [FormsModule, Pager, RouterLink, TranslatePipe],
  template: `
    @if (!accountId()) {
      <div class="d-flex flex-wrap align-items-center gap-3 mb-3">
        <div>
          <select id="help-filter" class="form-select" [attr.aria-label]="'État' | translate" [ngModel]="filter()" (ngModelChange)="filter.set($event); page.set(1)">
            @for (f of filters; track f.code) {
              <option [value]="f.code">{{ f.name | translate }}</option>
            }
          </select>
        </div>
        <div>
          <select id="help-subject" class="form-select" [attr.aria-label]="'Sujet' | translate" [ngModel]="subject()" (ngModelChange)="subject.set($event); page.set(1)">
            <option value="">{{ 'Tous les sujets' | translate }}</option>
            @for (s of subjects; track s.code) {
              <option [value]="s.code">{{ s.name | translate }}</option>
            }
          </select>
        </div>
        <div class="form-check mb-0">
          <input id="help-mine" type="checkbox" class="form-check-input" [ngModel]="mine()" (ngModelChange)="mine.set($event); page.set(1)" />
          <label class="form-check-label" for="help-mine">{{ 'Seulement celles que j\\'ai prises' | translate }}</label>
        </div>
      </div>
    }
    <section class="card" [attr.aria-label]="'Demandes d\\'aide' | translate">
      @if (problem(); as message) {
        <div class="kb-alert m-3" role="alert"><i class="bi bi-exclamation-triangle" aria-hidden="true"></i>{{ message }}</div>
      }
      @if (list(); as found) {
        @if (rows().length) {
          <div class="table-responsive">
            <table class="table table-striped table-hover kb-table">
              <thead>
                <tr>
                  <th scope="col">{{ 'Demande' | translate }}</th>
                  @if (!accountId()) { <th scope="col">{{ 'Compte' | translate }}</th> }
                  <th scope="col">{{ 'État' | translate }}</th>
                  <th scope="col">{{ 'Dernier message' | translate }}</th>
                  <th scope="col">{{ 'Prise par' | translate }}</th>
                </tr>
              </thead>
              <tbody>
                @for (r of rows(); track r.id) {
                  <tr>
                    <td>
                      <a [routerLink]="['/help', r.id]"><strong>{{ r.subject }}</strong></a>
                      <div class="small text-secondary">{{ r.authorName }}</div>
                      <div class="small text-break">{{ r.excerpt }}</div>
                    </td>
                    @if (!accountId()) {
                      <td class="text-break" [attr.data-label]="'Compte' | translate"><a [routerLink]="['/accounts', r.accountId]">{{ r.account }}</a></td>
                    }
                    <td [attr.data-label]="'État' | translate"><span class="badge" [class]="r.tone">{{ r.state }}</span></td>
                    <td class="text-nowrap" [attr.data-label]="'Dernier message' | translate">{{ r.last }}</td>
                    <td class="text-break" [attr.data-label]="'Prise par' | translate">{{ r.assignedTo ?? '—' }}</td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        } @else {
          <p class="card-body text-secondary mb-0">{{ 'Aucune demande d\\'aide.' | translate }}</p>
        }
        <kiwibi-pager [label]="'demandes' | translate" [current]="found.number" [total]="found.total" [size]="found.size" (choose)="page.set($event)" />
      } @else if (!problem()) {
        <p class="card-body text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
      }
    </section>
  `,
})
export class HelpList {
  /** Celles d'un seul compte : toutes, sans filtre. */
  readonly accountId = input<string>();

  protected readonly filters = filters;
  protected readonly subjects = (Object.keys(helpSubjects) as HelpSubject[]).map((code) => ({ code, name: helpSubjects[code] }));
  protected readonly page = signal(1);
  protected readonly filter = signal<HelpFilter>('open');
  protected readonly subject = signal<HelpSubject | ''>('');
  protected readonly mine = signal(false);

  private readonly resource = httpResource<Page<HelpRow>>(liveRequest(() => {
    const account = this.accountId();
    return {
      url: '/api/help',
      params: account
        ? { account, filter: 'all', page: this.page() }
        : { filter: this.filter(), mine: this.mine(), page: this.page(), ...(this.subject() ? { subject: this.subject() } : {}) },
    } as HttpResourceRequest;
  }));
  protected readonly list = latest(this.resource);
  protected readonly problem = computed(() => { const error = this.resource.error(); return error ? errorMessage(error) : null; });

  protected readonly rows = computed(() =>
    (this.list()?.items ?? []).map((r) => ({
      ...r,
      subject: t(helpSubjects[r.subject]),
      state: t(helpStates[r.state].name),
      tone: helpStates[r.state].tone,
      last: dateTime(r.lastAt),
    })),
  );
}
