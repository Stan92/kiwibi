import { HttpClient } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { errorMessage } from '@kiwibi/core/errors';
import { Toasts } from '@kiwibi/core/toasts';
import { RecoveryCodesDialog, TwoFactorDialog } from '@kiwibi/pages/account/two-factor-dialogs';
import { Band } from '@kiwibi/shared/band';
import { Dialogs } from '@kiwibi/shared/dialogs';
import { PasskeyList } from '@kiwibi/shared/passkey-list';
import { PasswordDialog } from '@kiwibi/shared/password-dialog';
import { t, mark } from '@kiwibi/core/translation';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { roleNames } from '../core/models';
import { OperatorSession } from '../core/session';

/** Lu au moment d'ouvrir la fenêtre : dans la langue du moment. */
const passwordLabel = () => t('Votre mot de passe');

/** Ses informations, et sa double authentification : chacun peut la désactiver et la réactiver. Les réglages communs sont dans « Paramètres ». */
@Component({
  imports: [Band, PasskeyList, TranslatePipe],
  template: `
    <kiwibi-band [heading]="'Mon compte' | translate" [home]="'Administration' | translate" />
    <div class="kb-content">
      @if (session.me(); as me) {
        <section class="card" [attr.aria-label]="'Identité' | translate">
          <div class="card-header kb-head"><h2 class="h3 mb-0">{{ 'Identité' | translate }}</h2></div>
          <dl class="card-body kb-facts mb-0">
            <dt>{{ 'Nom' | translate }}</dt><dd class="text-break">{{ me.displayName }}</dd>
            <dt>{{ 'Adresse e-mail' | translate }}</dt><dd class="text-break">{{ me.email }}</dd>
            <dt>{{ 'Rôle' | translate }}</dt><dd>{{ roleNames[me.role] | translate }}</dd>
          </dl>
        </section>
        <section class="card" [attr.aria-label]="'Double authentification' | translate">
          <div class="card-header kb-head"><h2 class="h3 mb-0">{{ 'Double authentification' | translate }}</h2></div>
          <div class="card-body">
            @if (me.twoFactorEnabled) {
              <p><span class="kb-state">{{ 'Activée' | translate }}</span> ·
                @switch (me.recoveryCodesLeft) {
                  @case (0) { {{ 'aucun code de secours restant' | translate }} }
                  @case (1) { {{ '1 code de secours restant' | translate }} }
                  @default { {{ '{{count}} codes de secours restants' | translate: { count: me.recoveryCodesLeft } }} }
                }</p>
              <button type="button" class="btn btn-danger" (click)="disable()">{{ 'Désactiver' | translate }}</button>
            } @else {
              <p><span class="kb-state off">{{ 'Désactivée' | translate }}</span> · {{ 'un mot de passe seul protège cet accès.' | translate }}</p>
              <button type="button" class="btn btn-primary" (click)="enable()">{{ 'Activer' | translate }}</button>
            }
          </div>
        </section>
        <kiwibi-passkeys [passwordLabel]="passwordText" />
        <section class="card" [attr.aria-label]="'Demandes d\\'aide' | translate">
          <div class="card-header kb-head"><h2 class="h3 mb-0">{{ 'Demandes d\\'aide' | translate }}</h2></div>
          <div class="card-body">
            <div class="form-check form-switch">
              <input
                id="help-mails" type="checkbox" class="form-check-input" role="switch" [checked]="me.helpMails" [disabled]="busy()"
                (change)="setMails('/api/me/help-mails', $any($event.target).checked)"
              />
              <label class="form-check-label" for="help-mails">{{ 'Recevoir un e-mail quand un client écrit au support' | translate }}</label>
            </div>
            <p class="small text-secondary mb-0 mt-2">{{ 'Une demande que vous avez prise vous est toujours signalée.' | translate }}</p>
          </div>
        </section>
        @if (session.isSuper()) {
          <section class="card" [attr.aria-label]="'État du service' | translate">
            <div class="card-header kb-head"><h2 class="h3 mb-0">{{ 'État du service' | translate }}</h2></div>
            <div class="card-body">
              <div class="form-check form-switch">
                <input
                  id="service-mails" type="checkbox" class="form-check-input" role="switch" [checked]="me.serviceMails" [disabled]="busy()"
                  (change)="setMails('/api/service/my-mails', $any($event.target).checked)"
                />
                <label class="form-check-label" for="service-mails">{{ 'Recevoir un e-mail quand le serveur de Kiwibi a un souci' | translate }}</label>
              </div>
            </div>
          </section>
        }
      }
    </div>
  `,
})
export class Account {
  protected readonly session = inject(OperatorSession);
  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly toasts = inject(Toasts);
  protected readonly roleNames = roleNames;
  protected readonly passwordText = passwordLabel();
  protected readonly busy = signal(false);

  protected async setMails(address: string, enabled: boolean): Promise<void> {
    this.busy.set(true);
    try {
      await firstValueFrom(this.http.put(address, { enabled }));
      await this.session.restore();
      this.toasts.success(enabled ? t('Vous recevrez ces e-mails.') : t('Vous ne recevrez plus ces e-mails.'));
    } catch (error) {
      this.toasts.failure(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }

  protected async disable(): Promise<void> {
    const dialog = await this.dialogs.open(PasswordDialog, {
      heading: t('Désactiver la double authentification'), label: t('Désactiver'), danger: true, passwordLabel: passwordLabel(),
      text: t('Votre accès ne sera plus protégé que par votre mot de passe.'),
      action: (password: string) => firstValueFrom(this.http.post('/api/me/two-factor/disable', { password })),
    });
    if (!dialog.done) return;
    await this.session.restore();
    this.toasts.success(t('Double authentification désactivée.'));
  }

  protected async enable(): Promise<void> {
    const dialog = await this.dialogs.open(TwoFactorDialog, { passwordLabel: mark('Votre mot de passe') });
    if (!dialog.done) return;
    await this.session.restore();
    await this.dialogs.open(RecoveryCodesDialog, { codes: dialog.codes });
  }
}
