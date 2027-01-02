import { HttpClient } from '@angular/common/http';
import { Component, computed, inject } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { Session } from '../../core/session';
import { AccountName } from '../../shared/account-name';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';
import { t } from '../../core/translation';
import { TranslatePipe } from '@ngx-translate/core';

/** Demander à changer d'adresse e-mail. Réussie, « address » contient celle à confirmer. */
@Component({
  imports: [AccountName, ReactiveFormsModule, DialogFrame, TranslatePipe],
  template: `
    <kiwibi-dialog
      [heading]="heading()" [label]="'Envoyer le lien' | translate" [busy]="busy()" [error]="error()"
      (save)="save()" (cancel)="close()"
    >
      <div [formGroup]="form">
        <p>{{ "Un lien sera envoyé à la nouvelle adresse. Rien ne change tant que vous ne l'avez pas ouvert." | translate }}</p>
        <label class="form-label" for="new-address">{{ 'Nouvelle adresse' | translate }}</label>
        <input id="new-address" type="email" class="form-control mb-3" formControlName="email" autocomplete="email" />
        <kiwibi-account-name [email]="session.profile()?.email" />
        <label class="form-label" for="address-password">{{ 'Votre mot de passe Kiwibi' | translate }}</label>
        <input
          id="address-password" type="password" class="form-control" formControlName="password"
          autocomplete="current-password"
        />
      </div>
    </kiwibi-dialog>
  `,
})
export class AddressDialog extends DialogBase {
  protected readonly heading = computed(() => t("Changer d'adresse e-mail"));
  address = '';

  private readonly http = inject(HttpClient);
  protected readonly session = inject(Session);
  protected readonly form = inject(NonNullableFormBuilder).group({ email: '', password: '' });

  protected save(): Promise<void> {
    return this.run(async () => {
      await firstValueFrom(this.http.post('/api/me/email', this.form.getRawValue()));
      this.address = this.form.getRawValue().email.trim();
    });
  }
}
