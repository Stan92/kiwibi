import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, inject } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { CopyField } from '../../shared/copy-field';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';
import { QrCode } from '../../shared/qr-code';
import { t, mark } from '../../core/translation';
import { TranslatePipe } from '@ngx-translate/core';

interface RecoveryCodes {
  codes: string[];
}

/** Activer la double authentification. Réussie, « codes » contient les codes de secours. */
@Component({
  imports: [ReactiveFormsModule, DialogFrame, CopyField, QrCode, TranslatePipe],
  template: `
    <kiwibi-dialog
      [heading]="'Activer la double authentification' | translate" [label]="'Activer' | translate" [busy]="busy() || !setup.hasValue()"
      [error]="error()" (save)="save()" (cancel)="close()"
    >
      @if (setup.hasValue()) {
        <div [formGroup]="form">
          <p>{{ '1. Dans une application comme Google Authenticator, Microsoft Authenticator ou Aegis, ajoutez un compte et scannez ce code.' | translate }}</p>
          <kiwibi-qr class="d-block text-center mb-3" [text]="setup.value().uri" [label]="qrLabel()" />
          <kiwibi-copy class="d-block mb-3" fieldId="two-factor-key" [label]="'Ou recopiez cette clé' | translate" [value]="key()" />
          <label class="form-label" for="two-factor-code">{{ "2. Code à six chiffres affiché par l'application" | translate }}</label>
          <input
            id="two-factor-code" class="form-control mb-3" formControlName="code" maxlength="10"
            inputmode="numeric" autocomplete="one-time-code"
          />
          <label class="form-label" for="two-factor-password">3. {{ passwordLabel | translate }}</label>
          <input
            id="two-factor-password" type="password" class="form-control" formControlName="password"
            autocomplete="current-password"
          />
        </div>
      } @else if (setup.error()) {
        <p class="mb-0" role="alert">{{ "La clé n'a pas pu être créée. Fermez cette fenêtre et réessayez." | translate }}</p>
      } @else {
        <p class="text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
      }
    </kiwibi-dialog>
  `,
})
export class TwoFactorDialog extends DialogBase {
  protected readonly qrLabel = computed(() => t("QR code à scanner dans l'application"));
  codes: string[] = [];
  /** Une clé : l'administration y met « Votre mot de passe ». */
  passwordLabel: string = mark('Votre mot de passe Kiwibi');

  private readonly http = inject(HttpClient);
  protected readonly form = inject(NonNullableFormBuilder).group({ code: '', password: '' });
  protected readonly setup = httpResource<{ key: string; uri: string }>(() => ({
    url: '/api/me/two-factor/prepare', method: 'POST',
  }));
  /** Par groupes de quatre, plus faciles à recopier. Les applications ignorent les espaces. */
  protected readonly key = computed(() => (this.setup.hasValue() ? this.setup.value().key.replace(/(.{4})(?=.)/g, '$1 ') : ''));

  protected save(): Promise<void> {
    return this.run(async () => {
      this.codes = (
        await firstValueFrom(this.http.post<RecoveryCodes>('/api/me/two-factor/enable', this.form.getRawValue()))
      ).codes;
    });
  }
}

/** Demande un code avant de retirer la protection ou de refaire les codes de secours. */
@Component({
  imports: [ReactiveFormsModule, DialogFrame, TranslatePipe],
  template: `
    <kiwibi-dialog
      [heading]="title" [label]="label" [danger]="danger" [busy]="busy()" [error]="error()" (save)="save()" (cancel)="close()"
    >
      <p>{{ text }}</p>
      <label class="form-label" for="confirm-code">{{ 'Code de votre application, ou un code de secours' | translate }}</label>
      <input
        id="confirm-code" class="form-control" [formControl]="code"
        autocomplete="one-time-code" autocapitalize="none" spellcheck="false"
      />
    </kiwibi-dialog>
  `,
})
export class CodeDialog extends DialogBase {
  title = '';
  text = '';
  label = '';
  danger = false;
  url = '';
  codes: string[] = [];

  private readonly http = inject(HttpClient);
  protected readonly code = inject(NonNullableFormBuilder).control('');

  protected save(): Promise<void> {
    return this.run(async () => {
      const answer = await firstValueFrom(this.http.post<RecoveryCodes | null>(this.url, { code: this.code.value }));
      this.codes = answer?.codes ?? [];
    });
  }
}

/** Les codes de secours, montrés une seule fois : le serveur ne les redonnera pas. */
@Component({
  imports: [DialogFrame, CopyField, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="'Codes de secours' | translate" [label]="keptLabel()" [closeOnly]="true" (save)="close()" (cancel)="close()">
      <p>
        {{ 'Si vous perdez votre téléphone, chacun de ces codes permet de vous connecter' | translate }} <strong>{{ 'une fois' | translate }}</strong>.
        {{ 'Gardez-les en lieu sûr, ailleurs que sur ce téléphone.' | translate }} <strong>{{ 'Ils ne seront plus affichés.' | translate }}</strong>
      </p>
      <ul class="kb-codes kb-code">
        @for (code of codes; track code) {
          <li>{{ code }}</li>
        }
      </ul>
      <kiwibi-copy class="d-block" fieldId="recovery-codes" [label]="'Tous les codes' | translate" [value]="codes.join(' ')" />
    </kiwibi-dialog>
  `,
})
export class RecoveryCodesDialog extends DialogBase {
  protected readonly keptLabel = computed(() => t("J'ai gardé ces codes"));
  codes: string[] = [];
}
