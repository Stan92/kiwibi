import { Component, inject } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { PageError } from '../core/errors';
import { DialogBase } from './dialog-base';
import { DialogFrame } from './dialog-frame';
import { t } from '../core/translation';

/** Redemande le mot de passe avant un geste grave. S'il y a une promesse à cocher, elle est exigée aussi. */
@Component({
  imports: [ReactiveFormsModule, DialogFrame],
  template: `
    <kiwibi-dialog
      [heading]="heading" [label]="label" [danger]="danger" [busy]="busy()" [error]="error()" (save)="save()" (cancel)="close()"
    >
      <div [formGroup]="form">
        <p>{{ text }}</p>
        @if (points.length) {
          <ul>
            @for (point of points; track point) {
              <li>{{ point }}</li>
            }
          </ul>
        }
        <label class="form-label" for="confirm-password">{{ passwordLabel }}</label>
        <input id="confirm-password" type="password" class="form-control" formControlName="password" autocomplete="current-password" />
        @if (pledge) {
          <div class="form-check mt-3">
            <input id="confirm-pledge" type="checkbox" class="form-check-input" formControlName="agreed" />
            <label class="form-check-label" for="confirm-pledge">{{ pledge }}</label>
          </div>
        }
      </div>
    </kiwibi-dialog>
  `,
})
export class PasswordDialog extends DialogBase {
  heading = '';
  text = '';
  /** Ce que ce geste change, un point par ligne. */
  points: string[] = [];
  label = '';
  danger = false;
  pledge = '';
  passwordLabel = t('Votre mot de passe Kiwibi');
  action: (password: string) => Promise<unknown> = async () => {};

  protected readonly form = inject(NonNullableFormBuilder).group({ password: '', agreed: false });

  protected save(): Promise<void> {
    return this.run(async () => {
      const { password, agreed } = this.form.getRawValue();
      if (this.pledge && !agreed) throw new PageError(t('Cochez la case pour confirmer.'));
      await this.action(password);
    });
  }
}
