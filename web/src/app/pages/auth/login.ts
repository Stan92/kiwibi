import { HttpClient } from '@angular/common/http';
import { Component, OnDestroy, OnInit, inject, input, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { Options } from '../../core/options';
import { Passkey, PasskeyChallenge, PasskeyEntry, createPasskey, deviceName, shouldOfferPasskey } from '../../core/passkeys';
import { AuthCard } from './auth-card';
import { Entry } from './entry';

@Component({
  imports: [ReactiveFormsModule, RouterLink, AuthCard, TranslatePipe],
  providers: [Options],
  template: `
    @if (offer()) {
      <kiwibi-auth-card [heading]="'Se connecter plus vite ?' | translate" [error]="error()">
        <p>{{ "La prochaine fois, entrez avec le visage, l'empreinte ou le code de ce téléphone, sans mot de passe ni second code." | translate }}</p>
        <button type="button" class="btn btn-primary w-100" [disabled]="busy()" (click)="createKey()">
          <i class="bi bi-fingerprint me-2" aria-hidden="true"></i>{{ "Créer une clé d'accès" | translate }}
        </button>
        <button type="button" class="btn btn-link w-100 mt-2" [disabled]="busy()" (click)="enter()">{{ 'Plus tard' | translate }}</button>
        <p class="small text-secondary text-center mt-2 mb-0">{{ "Vous pourrez toujours le faire dans « Mon compte »." | translate }}</p>
      </kiwibi-auth-card>
    } @else if (codeAsked()) {
      <kiwibi-auth-card [heading]="'Second code' | translate" [error]="error()">
        <form [formGroup]="second" (ngSubmit)="confirm()">
          <label class="form-label" for="code">{{ 'Code de votre application, ou un code de secours' | translate }}</label>
          <input
            id="code" class="form-control mb-3" formControlName="code"
            autocomplete="one-time-code" autocapitalize="none" spellcheck="false"
          />
          <button type="submit" class="btn btn-primary w-100" [disabled]="busy()">{{ 'Valider' | translate }}</button>
          <button type="button" class="btn btn-link w-100 mt-2" (click)="codeAsked.set(false)">{{ 'Revenir' | translate }}</button>
        </form>
      </kiwibi-auth-card>
    } @else {
      <kiwibi-auth-card [heading]="'Connexion' | translate" [error]="error()">
        @if (deleted()) {
          <p role="status"><i class="bi bi-check-lg me-1" aria-hidden="true"></i>{{ 'Votre compte est supprimé.' | translate }}</p>
        }
        <form [formGroup]="form" (ngSubmit)="login()">
          <label class="form-label" for="email">{{ 'Adresse e-mail' | translate }}</label>
          <!-- « webauthn » : le navigateur propose ici ses clés d'accès pour ce site, s'il en a. -->
          <input id="email" type="email" class="form-control mb-3" formControlName="email" autocomplete="username webauthn" />
          <label class="form-label" for="password">{{ 'Mot de passe' | translate }}</label>
          <input
            id="password" type="password" class="form-control"
            formControlName="password" autocomplete="current-password"
          />
          <p class="text-end mt-1 mb-3">
            @if (options.mail()) {
              <a routerLink="/forgotten-password">{{ 'Mot de passe oublié ?' | translate }}</a>
            }
          </p>
          <button type="submit" class="btn btn-primary w-100" [disabled]="busy()">{{ 'Se connecter' | translate }}</button>
        </form>
        @if (passkeys) {
          <div class="kb-or my-3"><span>{{ 'ou' | translate }}</span></div>
          <button type="button" class="btn btn-plain w-100" [disabled]="busy()" (click)="withPasskey()">
            <i class="bi bi-fingerprint me-2" aria-hidden="true"></i>{{ "Se connecter avec une clé d'accès" | translate }}
          </button>
        }
        @if (options.registrationOpen()) {
          <p class="text-center mt-3 mb-0">{{ 'Pas encore de compte ?' | translate }} <a routerLink="/register">{{ 'En créer un' | translate }}</a></p>
        }
      </kiwibi-auth-card>
    }
  `,
})
export class Login extends Entry implements OnInit, OnDestroy {
  /** La page demandée avant d'être renvoyé ici. */
  readonly returnUrl = input<string>();
  /** On arrive ici après avoir supprimé son compte. */
  readonly deleted = input<string>();

  private readonly fb = inject(NonNullableFormBuilder);
  protected readonly form = this.fb.group({ email: '', password: '' });
  protected readonly second = this.fb.group({ code: '' });
  protected readonly codeAsked = signal(false);
  protected readonly offer = signal(false);

  protected readonly options = inject(Options);
  private readonly http = inject(HttpClient);
  protected readonly passkey = new PasskeyEntry(
    () => firstValueFrom(this.http.post<PasskeyChallenge>('/api/auth/passkey/options', null)),
    (credential, state) => this.passkeySignIn(credential, state),
    (action) => this.run(action),
  );
  protected readonly passkeys = this.passkey.supported;

  ngOnInit(): void {
    this.passkey.start();
  }

  ngOnDestroy(): void {
    this.passkey.stop();
  }

  protected withPasskey(): Promise<void> {
    return this.passkey.use();
  }

  private async passkeySignIn(credential: object, state: string): Promise<void> {
    await this.session.loginWithPasskey(credential, state);
    await this.enter();
  }

  protected login(): Promise<void> {
    return this.run(async () => {
      const { email, password } = this.form.getRawValue();
      if (await this.session.login(email, password)) {
        this.second.reset();
        this.codeAsked.set(true);
      } else await this.afterPassword();
    });
  }

  protected confirm(): Promise<void> {
    return this.run(async () => {
      await this.session.confirmTwoFactor(this.second.getRawValue().code);
      await this.afterPassword();
    });
  }

  /** Entré par mot de passe : une fois par téléphone, proposer une clé d'accès. */
  private async afterPassword(): Promise<void> {
    const offer = await shouldOfferPasskey(async () =>
      (await firstValueFrom(this.http.get<Passkey[]>('/api/me/passkeys'))).length > 0).catch(() => false);
    if (offer && !this.session.sandbox()) this.offer.set(true);
    else await this.enter();
  }

  /** Le mot de passe vient d'être tapé : il sert à confirmer, sans le redemander. */
  protected createKey(): Promise<void> {
    return this.run(async () => {
      const challenge = await firstValueFrom(
        this.http.post<PasskeyChallenge>('/api/me/passkeys/options', { password: this.form.getRawValue().password }));
      const credential = await createPasskey(challenge.options);
      await firstValueFrom(this.http.post('/api/me/passkeys', { credential, state: challenge.state, name: deviceName() }));
      await this.enter();
    });
  }

  protected enter(): Promise<boolean> {
    return this.router.navigateByUrl(this.returnUrl() ?? '/');
  }
}
