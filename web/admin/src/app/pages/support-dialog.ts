import { Component, inject } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { PageError } from '@kiwibi/core/errors';
import { DialogBase } from '@kiwibi/shared/dialog-base';
import { DialogFrame } from '@kiwibi/shared/dialog-frame';
import { t } from '@kiwibi/core/translation';
import { TranslatePipe } from '@ngx-translate/core';

/** Une action sur un compte client qui demande un motif, et parfois le mot de passe du collaborateur. */
@Component({
  imports: [ReactiveFormsModule, DialogFrame, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="heading" [label]="label" [danger]="danger" [busy]="busy()" [error]="error()" (save)="save()" (cancel)="close()">
      <div [formGroup]="form">
        <p>{{ text }}</p>
        <label class="form-label" for="support-reason">{{ 'Motif' | translate }}</label>
        <textarea id="support-reason" class="form-control" rows="3" maxlength="500" formControlName="reason"></textarea>
        <p class="form-text">{{ 'Écrit au journal et envoyé au client par e-mail.' | translate }}</p>
        @if (password) {
          <label class="form-label" for="support-password">{{ 'Votre mot de passe' | translate }}</label>
          <input id="support-password" type="password" class="form-control" formControlName="password" autocomplete="current-password" />
        }
      </div>
    </kiwibi-dialog>
  `,
})
export class SupportDialog extends DialogBase {
  heading = '';
  text = '';
  label = '';
  danger = false;
  password = false;
  action: (reason: string, password: string) => Promise<unknown> = async () => {};

  protected readonly form = inject(NonNullableFormBuilder).group({ reason: '', password: '' });

  protected save(): Promise<void> {
    return this.run(async () => {
      const { reason, password } = this.form.getRawValue();
      if (!reason.trim()) throw new PageError(t('Indiquez le motif.'));
      await this.action(reason.trim(), password);
    });
  }
}
