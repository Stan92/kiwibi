import { HttpClient } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { Busy } from './busy';
import { EntryCard } from './entry-card';

@Component({
  imports: [ReactiveFormsModule, RouterLink, EntryCard, TranslatePipe],
  template: `
    <kiwibi-entry-card [heading]="'Mot de passe oublié' | translate" [error]="state.error()">
      @if (sent()) {
        <p role="status">{{ "Si cette adresse a un accès, un lien vient d'y être envoyé. Il est valable 24 heures." | translate }}</p>
      } @else {
        <form [formGroup]="form" (ngSubmit)="send()">
          <label class="form-label" for="email">{{ 'Adresse e-mail' | translate }}</label>
          <input id="email" type="email" class="form-control mb-3" formControlName="email" autocomplete="username" />
          <button type="submit" class="btn btn-primary w-100" [disabled]="state.busy()">{{ 'Recevoir un lien' | translate }}</button>
        </form>
      }
      <p class="text-center mt-3 mb-0"><a routerLink="/login">{{ 'Revenir à la connexion' | translate }}</a></p>
    </kiwibi-entry-card>
  `,
})
export class Forgotten {
  private readonly http = inject(HttpClient);
  protected readonly state = new Busy();
  protected readonly form = inject(NonNullableFormBuilder).group({ email: '' });
  protected readonly sent = signal(false);

  protected send(): Promise<void> {
    return this.state.run(async () => {
      await firstValueFrom(this.http.post('/api/auth/forgotten-password', this.form.getRawValue()));
      this.sent.set(true);
    });
  }
}
