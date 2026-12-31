import { httpResource } from '@angular/common/http';
import { Component, computed, signal } from '@angular/core';
import { errorMessage } from '@kiwibi/core/errors';
import { latest } from '@kiwibi/core/latest';
import { Page } from '@kiwibi/core/models';
import { Band } from '@kiwibi/shared/band';
import { Pager } from '@kiwibi/shared/pager';
import { TranslatePipe } from '@ngx-translate/core';
import { ActionView } from '../core/models';
import { ActionList } from './action-list';

/** Ce que les collaborateurs ont fait : ni modifiable ni effaçable, gardé 24 mois. */
@Component({
  imports: [ActionList, Band, Pager, TranslatePipe],
  template: `
    <kiwibi-band [heading]="'Journal' | translate" [home]="'Administration' | translate" />
    <div class="kb-content">
      @if (problem(); as message) {
        <div class="kb-alert" role="alert">
          <i class="bi bi-exclamation-triangle" aria-hidden="true"></i><span class="flex-grow-1">{{ message }}</span>
          <button type="button" class="btn btn-plain" (click)="journal.reload()">{{ 'Réessayer' | translate }}</button>
        </div>
      }
      <section class="card" [attr.aria-label]="'Journal des collaborateurs' | translate">
        <div class="card-header kb-head"><h2 class="h3 mb-0">{{ 'Actions des collaborateurs' | translate }}</h2></div>
        @if (list(); as found) {
          @if (found.items.length) {
            <kiwibi-action-list [actions]="found.items" />
          } @else {
            <p class="card-body text-secondary mb-0">{{ "Rien n'est encore noté." | translate }}</p>
          }
          <kiwibi-pager [label]="'actions' | translate" [current]="found.number" [total]="found.total" [size]="found.size" (choose)="page.set($event)" />
        } @else if (!problem()) {
          <p class="card-body text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
        }
      </section>
    </div>
  `,
})
export class JournalPage {
  protected readonly page = signal(1);
  protected readonly journal = httpResource<Page<ActionView>>(() => ({ url: '/api/journal', params: { page: this.page() } }));
  protected readonly list = latest(this.journal);
  protected readonly problem = computed(() => {
    const error = this.journal.error();
    return error ? errorMessage(error) : null;
  });
}
