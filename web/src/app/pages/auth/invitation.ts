import { httpResource } from '@angular/common/http';
import { Component, computed, inject } from '@angular/core';
import { ReactiveFormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { errorMessage } from '../../core/errors';
import { t } from '../../core/translation';
import { NewPassword, chosenPassword, newPasswordForm } from '../../shared/new-password';
import { AuthCard } from './auth-card';
import { Entry } from './entry';

/**
 * Un nouvel utilisateur choisit son mot de passe. Le jeton est après le « # » de l'adresse : le navigateur
 * n'envoie jamais cette partie au serveur, elle ne peut donc pas finir dans un journal.
 */
@Component({
  imports: [ReactiveFormsModule, RouterLink, AuthCard, NewPassword, TranslatePipe],
  template: `
    @if (invited.hasValue()) {
      <kiwibi-auth-card [heading]="welcome(invited.value().displayName)" [error]="error()">
        <form [formGroup]="form" (ngSubmit)="accept()">
          <label class="form-label" for="email">{{ 'Adresse e-mail, pour vous connecter' | translate }}</label>
          <input id="email" class="form-control mb-3" readonly autocomplete="username" [value]="invited.value().email" />
          <kiwibi-new-password [form]="form" />
          <button type="submit" class="btn btn-primary w-100" [disabled]="busy()">{{ 'Entrer dans Kiwibi' | translate }}</button>
        </form>
      </kiwibi-auth-card>
    } @else {
      <kiwibi-auth-card [heading]="'Invitation' | translate" [error]="refusal()">
        @if (refusal()) {
          <a routerLink="/login">{{ 'Aller à la connexion' | translate }}</a>
        } @else {
          <p class="mb-0">{{ "Lecture de l'invitation…" | translate }}</p>
        }
      </kiwibi-auth-card>
    }
  `,
})
export class Invitation extends Entry {
  private readonly token = inject(ActivatedRoute).snapshot.fragment ?? '';
  protected readonly form = newPasswordForm();

  protected readonly invited = httpResource<{ displayName: string; email: string }>(() => ({
    url: '/api/auth/invitation', method: 'POST', body: { token: this.token },
  }));
  protected readonly refusal = computed(() => {
    const error = this.invited.error();
    return error ? errorMessage(error) : null;
  });

  protected welcome(name: string): string {
    return t('Bienvenue, {{name}}', { name });
  }

  protected accept(): Promise<void> {
    return this.run(async () => {
      await this.session.acceptInvitation(this.token, chosenPassword(this.form));
      await this.router.navigateByUrl('/');
    });
  }
}
