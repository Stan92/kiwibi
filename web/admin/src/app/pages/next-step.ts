import { HttpClient } from '@angular/common/http';
import { Component, OnInit, computed, inject, input, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { CopyField } from '@kiwibi/shared/copy-field';
import { QrCode } from '@kiwibi/shared/qr-code';
import { mark } from '@kiwibi/core/translation';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { SetupView, SignInStep } from '../core/models';
import { OperatorSession } from '../core/session';
import { Busy } from './busy';
import { EntryCard } from './entry-card';

/** Après le mot de passe : le second code, ou le premier réglage de la double authentification, puis les codes de secours. */
@Component({
  selector: 'kiwibi-next-step',
  imports: [ReactiveFormsModule, CopyField, EntryCard, QrCode, TranslatePipe],
  template: `
    @if (codes(); as list) {
      <kiwibi-entry-card [heading]="'Codes de secours' | translate">
        <p>
          {{ 'Si vous perdez votre téléphone, chacun de ces codes permet de vous connecter' | translate }}
          <strong>{{ 'une fois' | translate }}</strong>. {{ 'Gardez-les en lieu sûr.' | translate }}
          <strong>{{ 'Ils ne seront plus affichés.' | translate }}</strong>
        </p>
        <ul class="kb-codes kb-code">
          @for (code of list; track code) {
            <li>{{ code }}</li>
          }
        </ul>
        <kiwibi-copy class="d-block mb-3" fieldId="recovery-codes" [label]="'Tous les codes' | translate" [value]="list.join(' ')" />
        <button type="button" class="btn btn-primary w-100" (click)="enter()">{{ "J'ai gardé ces codes" | translate }}</button>
      </kiwibi-entry-card>
    } @else if (step().next === 'setup') {
      <kiwibi-entry-card [heading]="'Double authentification' | translate" [error]="state.error()">
        @if (setup(); as view) {
          <form [formGroup]="form" (ngSubmit)="confirmSetup(view)">
            <p>{{ 'Elle est obligatoire. Dans une application comme Google Authenticator, Microsoft Authenticator ou Aegis, ajoutez un compte et scannez ce code.' | translate }}</p>
            <kiwibi-qr class="d-block text-center mb-3" [text]="view.uri" [label]="qrLabel | translate" />
            <kiwibi-copy class="d-block mb-3" fieldId="two-factor-key" [label]="'Ou recopiez cette clé' | translate" [value]="key()" />
            <label class="form-label" for="setup-code">{{ "Code à six chiffres affiché par l'application" | translate }}</label>
            <input id="setup-code" class="form-control mb-3" formControlName="code" maxlength="10" inputmode="numeric" autocomplete="one-time-code" />
            <button type="submit" class="btn btn-primary w-100" [disabled]="state.busy()">{{ 'Activer' | translate }}</button>
          </form>
        } @else if (!state.error()) {
          <p class="text-secondary mb-0">{{ 'Préparation de la clé…' | translate }}</p>
        }
      </kiwibi-entry-card>
    } @else {
      <kiwibi-entry-card [heading]="'Second code' | translate" [error]="state.error()">
        <form [formGroup]="form" (ngSubmit)="confirm()">
          <label class="form-label" for="code">{{ 'Code de votre application, ou un code de secours' | translate }}</label>
          <input id="code" class="form-control mb-3" formControlName="code" autocomplete="one-time-code" autocapitalize="none" spellcheck="false" />
          <button type="submit" class="btn btn-primary w-100" [disabled]="state.busy()">{{ 'Valider' | translate }}</button>
        </form>
      </kiwibi-entry-card>
    }
  `,
})
export class NextStep implements OnInit {
  readonly step = input.required<SignInStep>();

  private readonly http = inject(HttpClient);
  private readonly session = inject(OperatorSession);
  private readonly router = inject(Router);
  /** Une apostrophe : la clé est ici, plus simple que dans le modèle. */
  protected readonly qrLabel = mark("QR code à scanner dans l'application");
  protected readonly state = new Busy();
  protected readonly form = inject(NonNullableFormBuilder).group({ code: '' });
  protected readonly setup = signal<SetupView | null>(null);
  protected readonly codes = signal<string[] | null>(null);
  /** Par groupes de quatre, plus faciles à recopier. */
  protected readonly key = computed(() => this.setup()?.key.replace(/(.{4})(?=.)/g, '$1 ') ?? '');

  ngOnInit(): void {
    if (this.step().next === 'setup')
      void this.state.run(async () =>
        this.setup.set(await firstValueFrom(this.http.post<SetupView>('/api/auth/setup', { ticket: this.step().ticket }))),
      );
  }

  protected confirm(): Promise<void> {
    return this.state.run(async () => {
      const body = { ticket: this.step().ticket, code: this.form.getRawValue().code };
      await this.session.follow(await firstValueFrom(this.http.post<SignInStep>('/api/auth/two-factor', body)));
      await this.enter();
    });
  }

  protected confirmSetup(view: SetupView): Promise<void> {
    return this.state.run(async () => {
      const body = { ticket: view.ticket, code: this.form.getRawValue().code };
      const done = await firstValueFrom(this.http.post<{ recoveryCodes: string[] }>('/api/auth/setup/confirm', body));
      this.codes.set(done.recoveryCodes);
    });
  }

  protected async enter(): Promise<void> {
    await this.session.restore();
    await this.router.navigateByUrl('/');
  }
}
