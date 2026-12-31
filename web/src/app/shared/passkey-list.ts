import { httpResource } from '@angular/common/http';
import { Component, computed, inject, input } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { HttpClient } from '@angular/common/http';
import { Clock } from '../core/clock';
import { ago, dateTime } from '../core/format';
import { Passkey, passkeysSupported } from '../core/passkeys';
import { t } from '../core/translation';
import { Dialogs } from './dialogs';
import { AddPasskeyDialog, RenamePasskeyDialog } from './passkey-dialogs';
import { PasswordDialog } from './password-dialog';

/**
 * La carte « Clés d'accès » de « Mon compte », dans Kiwibi comme dans l'administration : la liste, ajouter,
 * renommer, supprimer. Sans clé, rien ne change : la personne se connecte avec son mot de passe.
 */
@Component({
  selector: 'kiwibi-passkeys',
  imports: [TranslatePipe],
  template: `
    <section class="card" aria-labelledby="passkeys-title">
      <div class="card-header kb-head"><h2 class="h3 mb-0" id="passkeys-title">{{ "Clés d'accès" | translate }}</h2></div>
      <div class="card-body pt-0">
        <p>{{ "Se connecter sans mot de passe ni second code, avec le visage, l'empreinte ou le code de son appareil. Le mot de passe reste valable." | translate }}</p>
        @if (list.hasValue()) {
          @if (rows().length) {
            <ul class="kb-events mb-3">
              @for (key of rows(); track key.id) {
                <li class="align-items-center">
                  <i class="bi bi-fingerprint" aria-hidden="true"></i>
                  <div class="kb-shrink">
                    <strong>{{ key.name }}</strong>
                    <div class="small text-secondary">
                      @if (key.used) {
                        {{ 'Créée le {{since}}, utilisée {{used}}' | translate: { since: key.since, used: key.used } }}
                      } @else {
                        {{ 'Créée le {{since}}, jamais utilisée' | translate: { since: key.since } }}
                      }
                    </div>
                  </div>
                  <div class="d-flex gap-2 ms-auto">
                    <button type="button" class="btn btn-plain" [attr.aria-label]="renameLabel(key.name)" (click)="rename(key)">{{ 'Renommer' | translate }}</button>
                    <button type="button" class="btn btn-plain" [attr.aria-label]="removeLabel(key.name)" (click)="remove(key)">{{ 'Supprimer' | translate }}</button>
                  </div>
                </li>
              }
            </ul>
          }
        } @else if (list.error()) {
          <p role="alert">{{ "La liste n'a pas pu être lue." | translate }}</p>
        }
        @if (supported) {
          <button type="button" class="btn btn-primary" (click)="add()">
            <i class="bi bi-fingerprint me-2" aria-hidden="true"></i>{{ "Ajouter une clé d'accès" | translate }}
          </button>
        } @else {
          <p class="text-secondary mb-0">{{ "Ce navigateur ne sait pas créer de clé d'accès. Essayez depuis votre téléphone, ou un navigateur à jour." | translate }}</p>
        }
      </div>
    </section>
  `,
})
export class PasskeyList {
  /** Le libellé du mot de passe redemandé : celui de Kiwibi, ou celui de l'administration. */
  readonly passwordLabel = input(t('Votre mot de passe Kiwibi'));

  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly clock = inject(Clock);
  protected readonly supported = passkeysSupported();
  protected readonly list = httpResource<Passkey[]>(() => '/api/me/passkeys');
  protected readonly rows = computed(() => (this.list.value() ?? []).map((key) => ({
    ...key, since: dateTime(key.createdAt), used: key.lastUsedAt ? ago(key.lastUsedAt, this.clock.now()) : null,
  })));

  protected renameLabel = (name: string) => t('Renommer {{name}}', { name });
  protected removeLabel = (name: string) => t('Supprimer {{name}}', { name });

  protected async add(): Promise<void> {
    const dialog = await this.dialogs.open(AddPasskeyDialog, { passwordLabel: this.passwordLabel() });
    if (dialog.done) this.list.reload();
  }

  protected async rename(key: Passkey): Promise<void> {
    if ((await this.dialogs.open(RenamePasskeyDialog, { passkeyId: key.id, name: key.name })).done) this.list.reload();
  }

  protected async remove(key: Passkey): Promise<void> {
    const dialog = await this.dialogs.open(PasswordDialog, {
      heading: t('Supprimer la clé « {{name}} »', { name: key.name }), label: t('Supprimer'), danger: true,
      text: t("Cette clé ne permettra plus de se connecter. Pensez aussi à l'effacer de l'appareil, dans ses réglages de mots de passe."),
      passwordLabel: this.passwordLabel(),
      action: (password) => firstValueFrom(this.http.post(`/api/me/passkeys/${key.id}/remove`, { password })),
    });
    if (dialog.done) this.list.reload();
  }
}
