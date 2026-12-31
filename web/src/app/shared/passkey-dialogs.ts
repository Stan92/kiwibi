import { HttpClient } from '@angular/common/http';
import { Component, OnInit, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { PageError, errorMessage } from '../core/errors';
import { PasskeyChallenge, createPasskey, deviceName } from '../core/passkeys';
import { t } from '../core/translation';
import { DialogBase } from './dialog-base';
import { DialogFrame } from './dialog-frame';

/**
 * Ajouter une clé d'accès, en deux temps : le mot de passe, puis « Créer la clé ». Le second bouton lance la
 * demande à l'appareil dans le geste même de la personne, ce que Safari exige.
 */
@Component({
  imports: [ReactiveFormsModule, DialogFrame, TranslatePipe],
  template: `
    <kiwibi-dialog
      [heading]="heading"
      [label]="challenge() ? ('Créer la clé' | translate) : ('Continuer' | translate)"
      [busy]="busy()" [error]="error()" (save)="save()" (cancel)="close()"
    >
      <div [formGroup]="form">
        @if (challenge()) {
          <p>{{ "Touchez « Créer la clé », puis suivez les instructions de votre appareil : Face ID, empreinte, code ou Windows Hello." | translate }}</p>
          <label class="form-label" for="passkey-name">{{ 'Nom de la clé' | translate }}</label>
          <input id="passkey-name" class="form-control" formControlName="name" maxlength="60" />
          <p class="form-text mb-0">{{ 'Pour la reconnaître dans la liste, par exemple « iPhone de Marie ».' | translate }}</p>
        } @else {
          <p>{{ "Une clé d'accès vous connecte sans mot de passe ni second code, avec le visage, l'empreinte ou le code de cet appareil. Elle ne marche que sur ce site." | translate }}</p>
          <label class="form-label" for="passkey-password">{{ passwordLabel }}</label>
          <input id="passkey-password" type="password" class="form-control" formControlName="password" autocomplete="current-password" />
        }
      </div>
    </kiwibi-dialog>
  `,
})
export class AddPasskeyDialog extends DialogBase {
  protected readonly heading = t("Ajouter une clé d'accès");
  passwordLabel = t('Votre mot de passe Kiwibi');

  private readonly http = inject(HttpClient);
  protected readonly form = inject(NonNullableFormBuilder).group({ password: '', name: deviceName() });
  protected readonly challenge = signal<PasskeyChallenge | null>(null);

  protected async save(): Promise<void> {
    const challenge = this.challenge();
    if (!challenge) {
      // Pas encore la clé : seulement le mot de passe, vérifié par le serveur. La fenêtre reste ouverte.
      this.busy.set(true);
      this.error.set(null);
      try {
        this.challenge.set(await firstValueFrom(
          this.http.post<PasskeyChallenge>('/api/me/passkeys/options', { password: this.form.getRawValue().password })));
      } catch (error) {
        this.error.set(errorMessage(error));
      } finally {
        this.busy.set(false);
      }
      return;
    }
    await this.run(async () => {
      const name = this.form.getRawValue().name.trim();
      if (!name) throw new PageError(t('Donnez un nom à la clé.'));
      const credential = await createPasskey(challenge.options);
      await firstValueFrom(this.http.post('/api/me/passkeys', { credential, state: challenge.state, name }));
    });
    // Un échange ne sert qu'une fois : après un refus, il faut en redemander un.
    if (!this.done) this.challenge.set(null);
  }
}

/** Renommer une clé d'accès. */
@Component({
  imports: [ReactiveFormsModule, DialogFrame, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="'Renommer la clé' | translate" [busy]="busy()" [error]="error()" (save)="save()" (cancel)="close()">
      <div [formGroup]="form">
        <label class="form-label" for="passkey-rename">{{ 'Nom de la clé' | translate }}</label>
        <input id="passkey-rename" class="form-control" formControlName="name" maxlength="60" />
      </div>
    </kiwibi-dialog>
  `,
})
export class RenamePasskeyDialog extends DialogBase implements OnInit {
  passkeyId = '';
  name = '';

  private readonly http = inject(HttpClient);
  protected readonly form = inject(NonNullableFormBuilder).group({ name: '' });

  ngOnInit(): void {
    this.form.setValue({ name: this.name });
  }

  protected save(): Promise<void> {
    return this.run(() => firstValueFrom(this.http.put(`/api/me/passkeys/${this.passkeyId}`, { name: this.form.getRawValue().name })));
  }
}
