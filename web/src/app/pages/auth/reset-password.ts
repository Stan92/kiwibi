import { HttpClient } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { ReactiveFormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { NewPassword, chosenPassword, newPasswordForm } from '../../shared/new-password';
import { AuthCard } from './auth-card';
import { Entry } from './entry';

/** Ouverte par le lien reçu par e-mail. Comme pour une invitation, le jeton est après le « # ». */
@Component({
  imports: [ReactiveFormsModule, RouterLink, AuthCard, NewPassword, TranslatePipe],
  template: `
    <kiwibi-auth-card [heading]="'Nouveau mot de passe' | translate" [error]="error()">
      @if (done()) {
        <p role="status">{{ 'Votre mot de passe est changé. Tous vos navigateurs ont été déconnectés.' | translate }}</p>
        <a class="btn btn-primary w-100" routerLink="/login">{{ 'Se connecter' | translate }}</a>
      } @else {
        <form [formGroup]="form" (ngSubmit)="save()">
          <kiwibi-new-password [form]="form" />
          <button type="submit" class="btn btn-primary w-100" [disabled]="busy()">{{ 'Enregistrer' | translate }}</button>
        </form>
        <p class="text-center mt-3 mb-0"><a routerLink="/forgotten-password">{{ 'Demander un nouveau lien' | translate }}</a></p>
      }
    </kiwibi-auth-card>
  `,
})
export class ResetPassword extends Entry {
  private readonly http = inject(HttpClient);
  private readonly token = inject(ActivatedRoute).snapshot.fragment ?? '';
  protected readonly form = newPasswordForm();
  protected readonly done = signal(false);

  protected save(): Promise<void> {
    return this.run(async () => {
      const password = chosenPassword(this.form);
      await firstValueFrom(this.http.post('/api/auth/password/reset', { token: this.token, password }));
      this.session.forget();
      this.done.set(true);
    });
  }
}
