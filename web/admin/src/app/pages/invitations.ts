import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, inject, linkedSignal, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { errorMessage } from '@kiwibi/core/errors';
import { dateTime } from '@kiwibi/core/format';
import { latest } from '@kiwibi/core/latest';
import { Page } from '@kiwibi/core/models';
import { Toasts } from '@kiwibi/core/toasts';
import { mark, t } from '@kiwibi/core/translation';
import { Band } from '@kiwibi/shared/band';
import { DialogBase } from '@kiwibi/shared/dialog-base';
import { DialogFrame } from '@kiwibi/shared/dialog-frame';
import { Dialogs } from '@kiwibi/shared/dialogs';
import { Pager } from '@kiwibi/shared/pager';
import { SearchBox } from '@kiwibi/shared/search-box';
import { TranslatePipe } from '@ngx-translate/core';
import { BsDropdownModule } from 'ngx-bootstrap/dropdown';
import { firstValueFrom } from 'rxjs';
import { liveRequest } from '../core/live';

type InvitationState = 'sending' | 'pending' | 'accepted' | 'expired' | 'cancelled' | 'failed';

interface InvitationRow {
  id: string;
  at: string;
  email: string;
  language: 'fr' | 'en';
  accountName: string | null;
  author: string;
  state: InvitationState;
  sentAt: string | null;
  expiresAt: string | null;
  acceptedAt: string | null;
  accountId: string | null;
  error: string | null;
}

const states: Record<InvitationState, string> = {
  sending: mark('Envoi en cours'),
  pending: mark('En attente'),
  accepted: mark('Acceptée'),
  expired: mark('Expirée'),
  cancelled: mark('Annulée'),
  failed: mark('Pas envoyée'),
};

/** Inviter quelqu'un à créer son propre compte : Kiwibi lui envoie un lien valable 7 jours. */
@Component({
  imports: [ReactiveFormsModule, DialogFrame, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="'Inviter un client' | translate" [label]="send | translate" [busy]="busy()" [error]="error()" (save)="save()" (cancel)="close()">
      <div [formGroup]="form">
        <label class="form-label" for="guest-email">{{ 'Adresse e-mail' | translate }}</label>
        <input id="guest-email" type="email" class="form-control mb-3" formControlName="email" autocomplete="off" />
        <label class="form-label" for="guest-language">{{ "Langue de l'e-mail" | translate }}</label>
        <select id="guest-language" class="form-select mb-3" formControlName="language">
          <option value="fr">Français</option>
          <option value="en">English</option>
        </select>
        <label class="form-label" for="guest-account">{{ 'Nom du compte proposé (facultatif)' | translate }}</label>
        <input id="guest-account" class="form-control" formControlName="accountName" maxlength="60" autocomplete="off" aria-describedby="guest-account-help" />
        <div id="guest-account-help" class="form-text mb-3">{{ 'La personne peut le changer en créant son compte.' | translate }}</div>
        <label class="form-label" for="guest-message">{{ 'Message personnel (facultatif)' | translate }}</label>
        <textarea id="guest-message" class="form-control" rows="3" formControlName="message" maxlength="500"></textarea>
        <p class="form-text mb-0">{{ "Le lien sert une seule fois, pendant 7 jours, pour cette adresse seulement. Il marche même si les inscriptions sont fermées. Vous serez prévenu par e-mail quand le compte sera créé." | translate }}</p>
      </div>
    </kiwibi-dialog>
  `,
})
export class InviteCustomerDialog extends DialogBase {
  private readonly http = inject(HttpClient);
  protected readonly send = mark("Envoyer l'invitation");
  protected readonly form = inject(NonNullableFormBuilder).group({ email: '', language: 'fr', accountName: '', message: '' });

  protected save(): Promise<void> {
    return this.run(() => firstValueFrom(this.http.post('/api/invitations', this.form.getRawValue())));
  }
}

/** Les invitations à créer son propre compte, ouvertes à tous les collaborateurs. */
@Component({
  imports: [Band, BsDropdownModule, Pager, RouterLink, SearchBox, TranslatePipe],
  template: `
    <kiwibi-band [heading]="'Invitations' | translate" [home]="'Administration' | translate" />
    <div class="kb-content">
      @if (problem(); as message) {
        <div class="kb-alert" role="alert">
          <i class="bi bi-exclamation-triangle" aria-hidden="true"></i><span class="flex-grow-1">{{ message }}</span>
          <button type="button" class="btn btn-plain" (click)="invitations.reload()">{{ 'Réessayer' | translate }}</button>
        </div>
      }
      <section class="card" [attr.aria-label]="'Filtres' | translate">
        <div class="card-body kb-filters">
          <kiwibi-search [hint]="'Adresse ou nom du compte' | translate" (search)="search.set($event)" />
        </div>
      </section>
      <section class="card" [attr.aria-label]="'Invitations' | translate">
        <div class="card-header kb-head">
          <h2 class="h3 mb-0">{{ 'Invitations à créer un compte' | translate }}</h2>
          <button type="button" class="btn btn-primary ms-auto" (click)="invite()">
            <i class="bi bi-envelope-plus me-1" aria-hidden="true"></i>{{ 'Inviter un client' | translate }}
          </button>
        </div>
        @if (list(); as found) {
          @if (rows().length) {
            <div class="table-responsive">
              <table class="table table-striped table-hover kb-table">
                <thead>
                  <tr>
                    <th scope="col">{{ 'Invité' | translate }}</th>
                    <th scope="col">{{ 'Invité par' | translate }}</th>
                    <th scope="col">{{ 'Date' | translate }}</th>
                    <th scope="col">{{ 'État' | translate }}</th>
                    <th scope="col"><span class="visually-hidden">{{ 'Actions' | translate }}</span></th>
                  </tr>
                </thead>
                <tbody>
                  @for (row of rows(); track row.id) {
                    <tr>
                      <td>
                        <strong class="text-break">{{ row.email }}</strong>
                        @if (row.accountName) { <div class="small text-secondary text-break">{{ row.accountName }}</div> }
                      </td>
                      <td [attr.data-label]="'Invité par' | translate">{{ row.author }}</td>
                      <td class="text-nowrap" [attr.data-label]="'Date' | translate">{{ row.when }}</td>
                      <td [attr.data-label]="'État' | translate">
                        @if (row.state === 'accepted' && row.accountId) {
                          <a class="kb-state" [routerLink]="['/accounts', row.accountId]">{{ states.accepted | translate }}</a>
                        } @else {
                          <span class="kb-state" [class.off]="row.state !== 'pending' && row.state !== 'sending'">{{ states[row.state] | translate }}</span>
                        }
                        @if (row.detail) { <div class="small text-secondary">{{ row.detail }}</div> }
                      </td>
                      <td class="text-end">
                        @if (row.state !== 'accepted' && row.state !== 'cancelled') {
                          <div dropdown container="body" placement="bottom right">
                            <button dropdownToggle type="button" class="btn btn-plain btn-icon" [attr.aria-label]="texts.actions(row.email)">
                              <i class="bi bi-three-dots-vertical" aria-hidden="true"></i>
                            </button>
                            <ul *dropdownMenu class="dropdown-menu dropdown-menu-end">
                              <li><button type="button" class="dropdown-item" (click)="resend(row)"><i class="bi bi-envelope me-2" aria-hidden="true"></i>{{ "Renvoyer l'invitation" | translate }}</button></li>
                              <li><button type="button" class="dropdown-item text-danger" (click)="cancel(row)"><i class="bi bi-x-circle me-2" aria-hidden="true"></i>{{ "Annuler l'invitation" | translate }}</button></li>
                            </ul>
                          </div>
                        }
                      </td>
                    </tr>
                  }
                </tbody>
              </table>
            </div>
          } @else {
            <p class="card-body text-secondary mb-0">{{ 'Aucune invitation ne correspond.' | translate }}</p>
          }
          <kiwibi-pager [label]="'invitations' | translate" [current]="found.number" [total]="found.total" [size]="found.size" (choose)="page.set($event)" />
        } @else if (!problem()) {
          <p class="card-body text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
        }
      </section>
    </div>
  `,
})
export class Invitations {
  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly toasts = inject(Toasts);
  protected readonly states = states;
  protected readonly texts = { actions: (email: string) => t('Actions pour {{name}}', { name: email }) };

  protected readonly search = signal('');
  /** Une nouvelle recherche ramène à la première page. */
  protected readonly page = linkedSignal({ source: this.search, computation: () => 1 });
  protected readonly invitations = httpResource<Page<InvitationRow>>(liveRequest(() => ({
    url: '/api/invitations',
    params: { page: this.page(), ...(this.search() && { search: this.search() }) },
  })));
  protected readonly list = latest(this.invitations);
  protected readonly rows = computed(() => (this.list()?.items ?? []).map((i) => ({ ...i, when: dateTime(i.at), detail: this.detail(i) })));
  protected readonly problem = computed(() => {
    const error = this.invitations.error();
    return error ? errorMessage(error) : null;
  });

  private detail(row: InvitationRow): string | null {
    switch (row.state) {
      case 'pending': return row.expiresAt ? t("Jusqu'au {{date}}", { date: dateTime(row.expiresAt) }) : null;
      case 'accepted': return row.acceptedAt ? dateTime(row.acceptedAt) : null;
      case 'failed': return row.error;
      default: return null;
    }
  }

  protected async invite(): Promise<void> {
    if ((await this.dialogs.open(InviteCustomerDialog, {})).done) {
      this.toasts.success(t("Invitation enregistrée : Kiwibi l'envoie."));
      this.invitations.reload();
    }
  }

  protected resend(row: InvitationRow): Promise<void> {
    return this.act(() => firstValueFrom(this.http.post(`/api/invitations/${row.id}/resend`, null)), t('Invitation renvoyée.'));
  }

  protected cancel(row: InvitationRow): Promise<void> {
    return this.act(() => firstValueFrom(this.http.post(`/api/invitations/${row.id}/cancel`, null)), t('Invitation annulée : son lien ne sert plus.'));
  }

  private async act(action: () => Promise<unknown>, success: string): Promise<void> {
    try {
      await action();
      this.toasts.success(success);
    } catch (error) {
      this.toasts.failure(errorMessage(error));
    }
    this.invitations.reload();
  }
}
