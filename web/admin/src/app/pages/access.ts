import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { ReactiveFormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { errorMessage } from '@kiwibi/core/errors';
import { NewPassword, chosenPassword, newPasswordForm } from '@kiwibi/shared/new-password';
import { t } from '@kiwibi/core/translation';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { SignInStep } from '../core/models';
import { OperatorSession } from '../core/session';
import { Busy } from './busy';
import { EntryCard } from './entry-card';
import { NextStep } from './next-step';

/**
 * Le lien reçu (invitation, premier accès, mot de passe oublié) : choisir son mot de passe. Le jeton est après le
 * « # » : le navigateur ne l'envoie à aucun serveur, il ne finit donc dans aucun journal.
 */
@Component({
  imports: [ReactiveFormsModule, RouterLink, EntryCard, NewPassword, NextStep, TranslatePipe],
  template: `
    @if (step(); as next) {
      <kiwibi-next-step [step]="next" />
    } @else if (link.hasValue()) {
      <kiwibi-entry-card [heading]="hello(link.value().displayName)" [error]="state.error()">
        <form [formGroup]="form" (ngSubmit)="accept()">
          <label class="form-label" for="email">{{ 'Adresse e-mail, pour vous connecter' | translate }}</label>
          <input id="email" class="form-control mb-3" readonly autocomplete="username" [value]="link.value().email" />
          <kiwibi-new-password [form]="form" />
          <button type="submit" class="btn btn-primary w-100" [disabled]="state.busy()">{{ 'Continuer' | translate }}</button>
        </form>
      </kiwibi-entry-card>
    } @else {
      <kiwibi-entry-card [heading]="'Accès' | translate" [error]="refusal()">
        @if (refusal()) {
          <a routerLink="/login">{{ 'Aller à la connexion' | translate }}</a>
        } @else {
          <p class="mb-0">{{ 'Lecture du lien…' | translate }}</p>
        }
      </kiwibi-entry-card>
    }
  `,
})
export class Access {
  private readonly http = inject(HttpClient);
  private readonly session = inject(OperatorSession);
  private readonly router = inject(Router);
  private readonly ticket = inject(ActivatedRoute).snapshot.fragment ?? '';
  protected readonly state = new Busy();
  protected readonly form = newPasswordForm();
  protected readonly step = signal<SignInStep | null>(null);

  protected readonly link = httpResource<{ email: string; displayName: string }>(() => ({
    url: '/api/auth/link', method: 'POST', body: { ticket: this.ticket },
  }));
  protected readonly refusal = computed(() => {
    const error = this.link.error();
    return error ? errorMessage(error) : null;
  });

  protected hello(name: string): string {
    return t('Bonjour, {{name}}', { name });
  }

  protected accept(): Promise<void> {
    return this.state.run(async () => {
      // Une session déjà ouverte dans ce navigateur est d'abord oubliée : le lien vaut pour la personne qu'il nomme.
      this.session.me.set(null);
      const body = { ticket: this.ticket, password: chosenPassword(this.form) };
      const step = await this.session.follow(await firstValueFrom(this.http.post<SignInStep>('/api/auth/link/accept', body)));
      if (step.next === 'done') await this.router.navigateByUrl('/');
      else this.step.set(step);
    });
  }
}
