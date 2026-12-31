import { HttpClient, httpResource } from '@angular/common/http';
import { Component, OnDestroy, OnInit, inject, signal } from '@angular/core';
import { PasskeyChallenge, PasskeyEntry } from '@kiwibi/core/passkeys';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { Options, SignInStep } from '../core/models';
import { OperatorSession } from '../core/session';
import { Busy } from './busy';
import { EntryCard } from './entry-card';
import { NextStep } from './next-step';

@Component({
  imports: [ReactiveFormsModule, RouterLink, EntryCard, NextStep, TranslatePipe],
  template: `
    @if (step(); as next) {
      <kiwibi-next-step [step]="next" />
    } @else {
      <kiwibi-entry-card [heading]="'Connexion' | translate" [error]="state.error()">
        <form [formGroup]="form" (ngSubmit)="login()">
          <label class="form-label" for="email">{{ 'Adresse e-mail' | translate }}</label>
          <input id="email" type="email" class="form-control mb-3" formControlName="email" autocomplete="username webauthn" />
          <label class="form-label" for="password">{{ 'Mot de passe' | translate }}</label>
          <input id="password" type="password" class="form-control" formControlName="password" autocomplete="current-password" />
          <p class="text-end mt-1 mb-3">
            @if (options.hasValue() && options.value().mail) {
              <a routerLink="/forgotten-password">{{ 'Mot de passe oublié ?' | translate }}</a>
            }
          </p>
          <button type="submit" class="btn btn-primary w-100" [disabled]="state.busy()">{{ 'Se connecter' | translate }}</button>
        </form>
        @if (passkey.supported) {
          <div class="kb-or my-3"><span>{{ 'ou' | translate }}</span></div>
          <button type="button" class="btn btn-plain w-100" [disabled]="state.busy()" (click)="passkey.use()">
            <i class="bi bi-fingerprint me-2" aria-hidden="true"></i>{{ "Se connecter avec une clé d'accès" | translate }}
          </button>
        }
      </kiwibi-entry-card>
    }
  `,
})
export class Login implements OnInit, OnDestroy {
  private readonly http = inject(HttpClient);
  private readonly session = inject(OperatorSession);
  private readonly router = inject(Router);
  protected readonly state = new Busy();
  protected readonly form = inject(NonNullableFormBuilder).group({ email: '', password: '' });
  protected readonly step = signal<SignInStep | null>(null);
  protected readonly options = httpResource<Options>(() => '/api/options');
  /** Une clé d'accès remplace le mot de passe et le second code. */
  protected readonly passkey = new PasskeyEntry(
    () => firstValueFrom(this.http.post<PasskeyChallenge>('/api/auth/passkey/options', null)),
    async (credential, state) => this.proceed(await firstValueFrom(this.http.post<SignInStep>('/api/auth/passkey', { credential, state }))),
    (action) => this.state.run(action),
  );

  ngOnInit(): void {
    this.passkey.start();
  }

  ngOnDestroy(): void {
    this.passkey.stop();
  }

  protected login(): Promise<void> {
    return this.state.run(async () => {
      await this.proceed(await firstValueFrom(this.http.post<SignInStep>('/api/auth/login', this.form.getRawValue())));
    });
  }

  private async proceed(answer: SignInStep): Promise<void> {
    const step = await this.session.follow(answer);
    if (step.next === 'done') await this.router.navigateByUrl('/');
    else this.step.set(step);
  }
}
