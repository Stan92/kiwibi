import { HttpClient } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { AuthCard } from './auth-card';
import { Entry } from './entry';

/** Demander un lien par e-mail. La page ne dit pas si l'adresse est connue : le serveur ne le dit pas non plus. */
@Component({
  imports: [ReactiveFormsModule, RouterLink, AuthCard, TranslatePipe],
  template: `
    <kiwibi-auth-card [heading]="'Mot de passe oublié' | translate" [error]="error()">
      @if (sentTo(); as address) {
        <p role="status">
          {{ 'Si' | translate }} <strong class="text-break">{{ address }}</strong>
          {{ 'correspond à un compte, un e-mail vient de partir. Son lien sert une seule fois, pendant une heure.' | translate }}
        </p>
        <p class="text-secondary">{{ 'Rien reçu après quelques minutes ? Regardez dans les courriers indésirables.' | translate }}</p>
      } @else {
        <form [formGroup]="form" (ngSubmit)="send()">
          <label class="form-label" for="email">{{ 'Votre adresse e-mail' | translate }}</label>
          <input id="email" type="email" class="form-control mb-3" formControlName="email" autocomplete="username" />
          <button type="submit" class="btn btn-primary w-100" [disabled]="busy()">{{ 'Recevoir un lien' | translate }}</button>
        </form>
      }
      <p class="text-center mt-3 mb-0"><a routerLink="/login">{{ 'Revenir à la connexion' | translate }}</a></p>
    </kiwibi-auth-card>
  `,
})
export class ForgottenPassword extends Entry {
  private readonly http = inject(HttpClient);
  protected readonly form = inject(NonNullableFormBuilder).group({ email: '' });
  protected readonly sentTo = signal<string | null>(null);

  protected send(): Promise<void> {
    return this.run(async () => {
      const { email } = this.form.getRawValue();
      await firstValueFrom(this.http.post('/api/auth/password/forgotten', { email }));
      this.sentTo.set(email.trim());
    });
  }
}
