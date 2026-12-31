import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, inject, linkedSignal, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { errorMessage } from '@kiwibi/core/errors';
import { dateTime } from '@kiwibi/core/format';
import { latest } from '@kiwibi/core/latest';
import { Page } from '@kiwibi/core/models';
import { Toasts } from '@kiwibi/core/toasts';
import { Band } from '@kiwibi/shared/band';
import { DialogBase } from '@kiwibi/shared/dialog-base';
import { DialogFrame } from '@kiwibi/shared/dialog-frame';
import { Dialogs } from '@kiwibi/shared/dialogs';
import { Pager } from '@kiwibi/shared/pager';
import { PasswordDialog } from '@kiwibi/shared/password-dialog';
import { SearchBox } from '@kiwibi/shared/search-box';
import { BsDropdownModule } from 'ngx-bootstrap/dropdown';
import { firstValueFrom } from 'rxjs';
import { mark, t } from '@kiwibi/core/translation';
import { TranslatePipe } from '@ngx-translate/core';
import { OperatorRole, OperatorView, roleNames } from '../core/models';

const roles = Object.entries(roleNames).map(([code, name]) => ({ code: code as OperatorRole, name }));

/** Inviter un collaborateur : il reçoit un lien par e-mail, valable 24 heures. */
@Component({
  imports: [ReactiveFormsModule, DialogFrame, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="'Inviter un collaborateur' | translate" [label]="send | translate" [busy]="busy()" [error]="error()" (save)="save()" (cancel)="close()">
      <div [formGroup]="form">
        <label class="form-label" for="invite-name">{{ 'Nom' | translate }}</label>
        <input id="invite-name" class="form-control mb-3" formControlName="displayName" autocomplete="off" />
        <label class="form-label" for="invite-email">{{ 'Adresse e-mail' | translate }}</label>
        <input id="invite-email" type="email" class="form-control mb-3" formControlName="email" autocomplete="off" />
        <label class="form-label" for="invite-role">{{ 'Rôle' | translate }}</label>
        <select id="invite-role" class="form-select" formControlName="role">
          @for (role of roles; track role.code) {
            <option [value]="role.code">{{ role.name | translate }}</option>
          }
        </select>
        <p class="form-text mb-0">{{ 'Un administrateur ne voit pas la liste des collaborateurs.' | translate }}</p>
      </div>
    </kiwibi-dialog>
  `,
})
export class InviteDialog extends DialogBase {
  private readonly http = inject(HttpClient);
  protected readonly roles = roles;
  protected readonly send = mark("Envoyer l'invitation");
  protected readonly form = inject(NonNullableFormBuilder).group({ displayName: '', email: '', role: 'administrator' as OperatorRole });

  protected save(): Promise<void> {
    return this.run(() => firstValueFrom(this.http.post('/api/operators', this.form.getRawValue())));
  }
}

/** Les collaborateurs : les personnes qui ont accès à l'administration. Réservé aux super administrateurs. */
@Component({
  imports: [Band, BsDropdownModule, Pager, SearchBox, TranslatePipe],
  template: `
    <kiwibi-band [heading]="'Collaborateurs' | translate" [home]="'Administration' | translate" />
    <div class="kb-content">
      @if (problem(); as message) {
        <div class="kb-alert" role="alert">
          <i class="bi bi-exclamation-triangle" aria-hidden="true"></i><span class="flex-grow-1">{{ message }}</span>
          <button type="button" class="btn btn-plain" (click)="operators.reload()">{{ 'Réessayer' | translate }}</button>
        </div>
      }
      <section class="card" [attr.aria-label]="'Filtres' | translate">
        <div class="card-body kb-filters">
          <kiwibi-search [hint]="'Nom ou adresse' | translate" (search)="search.set($event)" />
        </div>
      </section>
      <section class="card" [attr.aria-label]="'Collaborateurs' | translate">
        <div class="card-header kb-head">
          <h2 class="h3 mb-0">{{ 'Collaborateurs' | translate }}</h2>
          <button type="button" class="btn btn-primary ms-auto" (click)="invite()">
            <i class="bi bi-person-plus me-1" aria-hidden="true"></i>{{ 'Inviter' | translate }}
          </button>
        </div>
        @if (list(); as found) {
          @if (rows().length) {
          <div class="table-responsive">
            <table class="table table-striped table-hover kb-table">
              <thead>
                <tr>
                  <th scope="col">{{ 'Collaborateur' | translate }}</th>
                  <th scope="col">{{ 'Rôle' | translate }}</th>
                  <th scope="col">{{ 'Double authentification' | translate }}</th>
                  <th scope="col">{{ 'Dernière connexion' | translate }}</th>
                  <th scope="col"><span class="visually-hidden">{{ 'Actions' | translate }}</span></th>
                </tr>
              </thead>
              <tbody>
                @for (row of rows(); track row.id) {
                  <tr>
                    <td>
                      <strong class="text-break">{{ row.displayName }}</strong>@if (row.you) { <span class="text-secondary"> ({{ 'vous' | translate }})</span> }
                      <div class="small text-secondary text-break">{{ row.email }}</div>
                    </td>
                    <td [attr.data-label]="'Rôle' | translate">
                      @if (row.you) {
                        {{ roleNames[row.role] | translate }}
                      } @else {
                        <select class="form-select form-select-sm kb-role-select" [attr.aria-label]="texts.role(row.displayName)" [value]="row.role" (change)="changeRole(row, $any($event.target).value)">
                          @for (role of roles; track role.code) {
                            <option [value]="role.code" [selected]="role.code === row.role">{{ role.name | translate }}</option>
                          }
                        </select>
                      }
                    </td>
                    <td [attr.data-label]="'Double authentification' | translate">
                      @if (row.pending) {
                        <span class="kb-state off">{{ 'Invitation en attente' | translate }}</span>
                      } @else {
                        <span class="kb-state" [class.off]="!row.twoFactorEnabled">{{ row.twoFactorEnabled ? (texts.on | translate) : (texts.off | translate) }}</span>
                      }
                    </td>
                    <td class="text-nowrap" [attr.data-label]="'Dernière connexion' | translate">{{ row.last }}</td>
                    <td class="text-end">
                      @if (!row.you) {
                        <div dropdown container="body" placement="bottom right">
                          <button dropdownToggle type="button" class="btn btn-plain btn-icon" [attr.aria-label]="texts.actions(row.displayName)">
                            <i class="bi bi-three-dots-vertical" aria-hidden="true"></i>
                          </button>
                          <ul *dropdownMenu class="dropdown-menu dropdown-menu-end">
                            @if (row.pending) {
                              <li><button type="button" class="dropdown-item" (click)="resend(row)"><i class="bi bi-envelope me-2" aria-hidden="true"></i>{{ "Renvoyer l'invitation" | translate }}</button></li>
                            } @else {
                              <li><button type="button" class="dropdown-item" (click)="resetTwoFactor(row)"><i class="bi bi-shield-x me-2" aria-hidden="true"></i>{{ 'Réinitialiser la double authentification' | translate }}</button></li>
                            }
                            <li><button type="button" class="dropdown-item text-danger" (click)="remove(row)"><i class="bi bi-person-x me-2" aria-hidden="true"></i>{{ 'Retirer' | translate }}</button></li>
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
            <p class="card-body text-secondary mb-0">{{ 'Aucun collaborateur ne correspond.' | translate }}</p>
          }
          <kiwibi-pager [label]="'collaborateurs' | translate" [current]="found.number" [total]="found.total" [size]="found.size" (choose)="page.set($event)" />
        } @else if (!problem()) {
          <p class="card-body text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
        }
      </section>
    </div>
  `,
})
export class Operators {
  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly toasts = inject(Toasts);
  protected readonly roles = roles;
  protected readonly roleNames = roleNames;

  protected readonly texts = {
    on: mark('Activée'),
    off: mark('Désactivée'),
    role: (name: string) => t('Rôle de {{name}}', { name }),
    actions: (name: string) => t('Actions pour {{name}}', { name }),
  };

  protected readonly search = signal('');
  /** Une nouvelle recherche ramène à la première page. */
  protected readonly page = linkedSignal({ source: this.search, computation: () => 1 });
  protected readonly operators = httpResource<Page<OperatorView>>(() => ({
    url: '/api/operators',
    params: { page: this.page(), ...(this.search() && { search: this.search() }) },
  }));
  protected readonly list = latest(this.operators);
  protected readonly rows = computed(() =>
    (this.list()?.items ?? []).map((o) => ({ ...o, last: o.lastSignInAt ? dateTime(o.lastSignInAt) : t('Jamais') })));
  protected readonly problem = computed(() => {
    const error = this.operators.error();
    return error ? errorMessage(error) : null;
  });

  protected async invite(): Promise<void> {
    if ((await this.dialogs.open(InviteDialog, {})).done) {
      this.toasts.success(t('Invitation envoyée.'));
      this.operators.reload();
    }
  }

  protected async changeRole(row: OperatorView, role: OperatorRole): Promise<void> {
    await this.act(() => firstValueFrom(this.http.post(`/api/operators/${row.id}/role`, { role })), t('{{name}} : {{role}}.', { name: row.displayName, role: t(roleNames[role]) }));
  }

  protected async resend(row: OperatorView): Promise<void> {
    await this.act(() => firstValueFrom(this.http.post(`/api/operators/${row.id}/invitation`, null)), t('Invitation renvoyée.'));
  }

  protected async resetTwoFactor(row: OperatorView): Promise<void> {
    await this.withPassword(row, 'two-factor/reset', {
      heading: t('Réinitialiser la double authentification'), label: t('Réinitialiser'),
      text: t('{{name}} est déconnecté et la réglera de nouveau à sa prochaine connexion. Son ancien téléphone ne donnera plus de bons codes.', { name: row.displayName }),
    }, t('Double authentification réinitialisée.'));
  }

  protected async remove(row: OperatorView): Promise<void> {
    await this.withPassword(row, 'remove', {
      heading: t('Retirer {{name}}', { name: row.displayName }), label: t('Retirer'), danger: true,
      text: t("Son accès à l'administration est supprimé tout de suite. Le journal garde ses actions."),
    }, t('{{name}} est retiré.', { name: row.displayName }));
  }

  private async withPassword(row: OperatorView, path: string, texts: Partial<PasswordDialog>, success: string): Promise<void> {
    const dialog = await this.dialogs.open(PasswordDialog, {
      ...texts, passwordLabel: t('Votre mot de passe'),
      action: (password: string) => firstValueFrom(this.http.post(`/api/operators/${row.id}/${path}`, { password })),
    });
    if (!dialog.done) return;
    this.toasts.success(success);
    this.operators.reload();
  }

  private async act(action: () => Promise<unknown>, success: string): Promise<void> {
    try {
      await action();
      this.toasts.success(success);
    } catch (error) {
      this.toasts.failure(errorMessage(error));
    }
    this.operators.reload();
  }
}
