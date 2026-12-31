import { httpResource } from '@angular/common/http';
import { Component, computed, effect, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { errorMessage } from '../../core/errors';
import { Language, switchLanguage } from '../../core/language';
import { Options } from '../../core/options';
import { NewPassword, chosenPassword, newPasswordForm } from '../../shared/new-password';
import { AuthCard } from './auth-card';
import { Entry } from './entry';

/** Ce que le serveur dit d'une invitation de l'équipe Kiwibi. <c>taken</c> : l'adresse a déjà un compte. */
interface SignUpInvitation {
  email: string;
  accountName: string | null;
  language: Language;
  taken: boolean;
}

/**
 * L'inscription. Avec une invitation de l'équipe Kiwibi, son lien est après le « # » (le navigateur ne l'envoie jamais
 * au serveur dans l'adresse) : l'adresse est imposée, et la page marche même quand les inscriptions sont fermées.
 */
@Component({
  imports: [ReactiveFormsModule, RouterLink, AuthCard, NewPassword, TranslatePipe],
  providers: [Options],
  template: `
    @if (sentTo(); as email) {
      <kiwibi-auth-card [heading]="'Vérifiez votre boîte de réception' | translate">
        <div role="status">
          <p>{{ "Nous venons d'envoyer un lien à" | translate }} <strong class="text-break">{{ email }}</strong>{{ '. Ouvrez-le pour confirmer votre adresse et terminer votre inscription.' | translate }}</p>
          <p class="mb-0">{{ "Ce lien n'est valable qu'une heure : passé ce délai, l'inscription est effacée et il faudra recommencer. Rien reçu ? Regardez dans les courriers indésirables." | translate }}</p>
        </div>
        <p class="text-center mt-3 mb-0"><a routerLink="/login">{{ 'Retour à la connexion' | translate }}</a></p>
      </kiwibi-auth-card>
    } @else if (token && !invited()) {
      <kiwibi-auth-card [heading]="'Invitation' | translate" [error]="refusal()">
        @if (refusal()) {
          <a routerLink="/login">{{ 'Aller à la connexion' | translate }}</a>
        } @else {
          <p class="mb-0">{{ "Lecture de l'invitation…" | translate }}</p>
        }
      </kiwibi-auth-card>
    } @else if (invited()?.taken) {
      <kiwibi-auth-card [heading]="'Vous avez déjà un compte' | translate">
        <p>
          {{ "L'adresse" | translate }} <strong class="text-break">{{ invited()!.email }}</strong>
          {{ 'sert déjà à un compte Kiwibi : aucun autre ne peut être créé avec elle.' | translate }}
        </p>
        <a class="btn btn-primary w-100" routerLink="/login">{{ 'Se connecter' | translate }}</a>
      </kiwibi-auth-card>
    } @else {
      <kiwibi-auth-card [heading]="'Créer un compte' | translate" [error]="error()">
        @if (invited()) {
          <p>{{ "Vous êtes invité par l'équipe Kiwibi. Choisissez votre nom, celui de votre compte et votre mot de passe." | translate }}</p>
        }
        <form [formGroup]="form" (ngSubmit)="register()">
          <label class="form-label" for="name">{{ 'Votre nom' | translate }}</label>
          <input id="name" class="form-control mb-3" formControlName="displayName" maxlength="60" autocomplete="name" />
          <label class="form-label" for="account">{{ 'Nom du compte' | translate }}</label>
          <input
            id="account" class="form-control" formControlName="accountName" maxlength="60"
            autocomplete="organization" aria-describedby="account-help"
          />
          <div id="account-help" class="form-text mb-3">{{ 'Votre famille ou votre entreprise, par exemple.' | translate }}</div>
          <label class="form-label" for="email">{{ 'Adresse e-mail' | translate }}</label>
          @if (invited(); as invitation) {
            <input id="email" type="email" class="form-control mb-3" readonly autocomplete="username" [value]="invitation.email" />
          } @else {
            <input id="email" type="email" class="form-control mb-3" formControlName="email" autocomplete="username" />
          }
          <!-- Un piège à robots : caché aux personnes et aux lecteurs d'écran, il doit rester vide. -->
          <div class="kb-trap" aria-hidden="true">
            <label for="website">Site web</label>
            <input id="website" formControlName="website" tabindex="-1" autocomplete="off" />
          </div>
          <kiwibi-new-password [form]="secret" [label]="'Mot de passe' | translate" />
          <button type="submit" class="btn btn-primary w-100" [disabled]="busy()">{{ 'Créer le compte' | translate }}</button>
        </form>
        <p class="text-center mt-3 mb-0">{{ 'Déjà un compte ?' | translate }} <a routerLink="/login">{{ 'Se connecter' | translate }}</a></p>
      </kiwibi-auth-card>
    }
  `,
})
export class Register extends Entry {
  private readonly options = inject(Options);
  protected readonly token = inject(ActivatedRoute).snapshot.fragment ?? '';
  protected readonly form = inject(NonNullableFormBuilder).group({
    displayName: '', accountName: '', email: '', website: '',
  });
  protected readonly secret = newPasswordForm();
  /** L'adresse où le lien est parti : l'inscription attend sa confirmation. */
  protected readonly sentTo = signal<string | null>(null);

  private readonly invitation = httpResource<SignUpInvitation>(() =>
    this.token ? { url: '/api/auth/sign-up-invitation', method: 'POST', body: { token: this.token } } : undefined);
  protected readonly invited = computed(() => (this.invitation.hasValue() ? this.invitation.value() : null));
  protected readonly refusal = computed(() => {
    const error = this.invitation.error();
    return error ? errorMessage(error) : null;
  });

  constructor() {
    super();
    // Une seule fois : le nom proposé, et la langue choisie par l'équipe Kiwibi pour l'e-mail.
    effect(() => {
      const invitation = this.invited();
      if (!invitation) return;
      if (invitation.accountName && !this.form.controls.accountName.value) this.form.controls.accountName.setValue(invitation.accountName);
      void switchLanguage(invitation.language);
    });
  }

  protected register(): Promise<void> {
    return this.run(async () => {
      const values = this.form.getRawValue();
      const invitation = this.invited();
      const pending = await this.session.register({
        ...values, email: invitation?.email ?? values.email, password: chosenPassword(this.secret), form: this.options.form(),
        ...(invitation ? { invitation: this.token } : {}),
      });
      if (pending) this.sentTo.set(values.email.trim());
      else await this.router.navigateByUrl('/');
    });
  }
}
