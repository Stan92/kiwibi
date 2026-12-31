import { httpResource } from '@angular/common/http';
import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { errorMessage } from '../../core/errors';
import { dateTime } from '../../core/format';
import { HelpRow, helpStates, helpSubjects } from '../../core/help';
import { latest } from '../../core/latest';
import { Live } from '../../core/live';
import { Page } from '../../core/models';
import { t } from '../../core/translation';
import { reloader } from '../../core/refresh';
import { Band } from '../../shared/band';
import { Dialogs } from '../../shared/dialogs';
import { Pager } from '../../shared/pager';
import { HelpDialog } from './help-dialog';

/** « Aide et support » : les demandes écrites par la personne, et de quoi en écrire une. */
@Component({
  imports: [Band, Pager, RouterLink, TranslatePipe],
  template: `
    <kiwibi-band [heading]="'Aide et support' | translate" />
    <div class="kb-content">
      @if (problem(); as message) {
        <div class="kb-alert" role="alert">
          <i class="bi bi-exclamation-triangle" aria-hidden="true"></i>
          <span class="flex-grow-1">{{ message }}</span>
          <button type="button" class="btn btn-plain" (click)="threads.reload()">{{ 'Réessayer' | translate }}</button>
        </div>
      }
      <section class="card" [attr.aria-label]="'Mes demandes' | translate">
        <div class="card-header kb-head">
          <h2 class="h3 mb-0">{{ 'Mes demandes' | translate }}</h2>
          <button type="button" class="btn btn-primary" (click)="ask()">
            <i class="bi bi-chat-dots me-2" aria-hidden="true"></i>{{ 'Écrire au support' | translate }}
          </button>
        </div>
        <p class="card-body small text-secondary mb-0 pb-0">
          {{ 'L\\'équipe Kiwibi vous répond ici, et vous prévient par e-mail et sur votre téléphone. Seul vous voyez vos demandes.' | translate }}
        </p>
        @if (rows().length) {
          <ul class="list-group list-group-flush mt-2">
            @for (row of rows(); track row.id) {
              <li class="list-group-item">
                <a class="d-flex flex-wrap align-items-start gap-2 text-reset text-decoration-none" [routerLink]="['/support', row.id]">
                  <div class="flex-grow-1">
                    <strong>{{ row.subject }}</strong>
                    @if (row.deviceName) { <span class="text-secondary"> · {{ row.deviceName }}</span> }
                    <div class="small text-secondary text-break">{{ row.excerpt }}</div>
                    <div class="small text-secondary">{{ row.last }}</div>
                  </div>
                  <span class="badge" [class]="row.tone">{{ row.state }}</span>
                </a>
              </li>
            }
          </ul>
        } @else if (list()) {
          <p class="card-body text-secondary mb-0">{{ 'Vous n\\'avez écrit aucune demande.' | translate }}</p>
        } @else if (!problem()) {
          <p class="card-body text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
        }
        @if (list(); as found) {
          <kiwibi-pager [label]="'demandes' | translate" [current]="found.number" [total]="found.total" [size]="found.size" (choose)="page.set($event)" />
        }
      </section>
    </div>
  `,
})
export class SupportPage {
  private readonly dialogs = inject(Dialogs);
  private readonly router = inject(Router);

  protected readonly page = signal(1);
  protected readonly threads = httpResource<Page<HelpRow>>(() => ({ url: '/api/help', params: { page: this.page() } }));
  protected readonly list = latest(this.threads);
  private readonly reload = reloader(this.threads);

  constructor() {
    const live = inject(Live);
    effect(() => {
      if (live.changes() > 0 || live.mine()?.kind === 'help') untracked(this.reload);
    });
  }

  protected readonly rows = computed(() =>
    (this.list()?.items ?? []).map((row) => ({
      ...row,
      subject: t(helpSubjects[row.subject]),
      state: t(helpStates[row.state].name),
      tone: helpStates[row.state].tone,
      last: dateTime(row.lastAt),
    })),
  );

  protected readonly problem = computed(() => {
    const error = this.threads.error();
    return error ? errorMessage(error) : null;
  });

  protected async ask(): Promise<void> {
    const dialog = await this.dialogs.open(HelpDialog, {}, true);
    if (dialog.created) await this.router.navigate(['/support', dialog.created.id]);
  }
}
