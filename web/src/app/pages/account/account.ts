import { AccountName } from '../../shared/account-name';
import { PasskeyList } from '../../shared/passkey-list';
import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, inject, input, signal } from '@angular/core';
import { Router } from '@angular/router';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { Assistant } from '../../core/assistant';
import { describeBrowser } from '../../core/browser';
import { Clock } from '../../core/clock';
import { ago, dateTime } from '../../core/format';
import { latest } from '../../core/latest';
import { localPages } from '../../core/local-pages';
import { roleNames } from '../../core/models';
import { Options } from '../../core/options';
import { language } from '../../core/locale';
import { Session } from '../../core/session';
import { DisplaySettings } from './display-settings';
import { Band } from '../../shared/band';
import { Dialogs } from '../../shared/dialogs';
import { NewPassword, chosenPassword, newPasswordForm } from '../../shared/new-password';
import { Pager } from '../../shared/pager';
import { t } from '../../core/translation';
import { TranslatePipe } from '@ngx-translate/core';
import { Tab, TabBar } from '../../shared/tab-bar';
import { AddressDialog } from './address-dialog';
import { AlertPreferences } from './alert-preferences';
import { NotificationChoicesCard } from './notification-choices';
import { ThisDevice } from './this-device';
import { AccountLogo } from './account-logo';
import { AiKeys } from './ai-keys';
import { Assistance } from './assistance';
import { AssistantTone } from './assistant-tone';
import { BulletinSettings } from './bulletin-settings';
import { LinkedApps } from './linked-apps';
import { MyData } from './my-data';
import { ReadingMailsCard } from './reading-mails';
import { Outcome, Sending } from './sending';
import { CodeDialog, RecoveryCodesDialog, TwoFactorDialog } from './two-factor-dialogs';

interface OpenSession {
  id: string;
  browser: string | null;
  createdAt: string;
  lastUsedAt: string;
  current: boolean;
}

/** Le profil de la personne connectée, sa sécurité et ses navigateurs. */
@Component({
  imports: [AccountLogo, AccountName, AiKeys, AlertPreferences, Assistance, AssistantTone, Band, BulletinSettings, DisplaySettings, LinkedApps, MyData, NewPassword, NotificationChoicesCard, Outcome, Pager, PasskeyList, ReactiveFormsModule, ReadingMailsCard, TabBar, ThisDevice, TranslatePipe],
  providers: [Options],
  templateUrl: './account.html',
})
export class Account {
  /** La rubrique ouverte, gardée dans l'adresse (« ?tab=notifications ») : un lien peut y mener. */
  readonly tab = input<string>();
  protected readonly tabs = computed<readonly Tab[]>(() => [
    { code: 'security', name: t('Profil et sécurité'), icon: 'bi-person' },
    // Un espace d'essai n'envoie rien, et son IA est celle de la plateforme : ces rubriques n'y auraient rien à régler.
    ...(this.session.sandbox() ? [] : [
      { code: 'notifications', name: t('Notifications'), icon: 'bi-bell' },
      { code: 'apps', name: t('Applications et IA'), icon: 'bi-stars' },
    ]),
    { code: 'data', name: t('Mes données'), icon: 'bi-database' },
    // Ouvrir le compte à l'équipe Kiwibi est l'affaire du seul super administrateur ; un espace d'essai n'a pas d'assistance.
    ...(this.session.isSuper() && !this.session.sandbox() ? [{ code: 'assistance', name: t('Assistance'), icon: 'bi-life-preserver' }] : []),
  ]);
  protected readonly active = computed(() => this.tabs().find((tab) => tab.code === this.tab())?.code ?? this.tabs()[0].code);
  private readonly router = inject(Router);

  protected open(tab: string): void {
    void this.router.navigate([], { queryParams: { tab }, queryParamsHandling: 'merge', replaceUrl: true });
  }

  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly clock = inject(Clock);
  private readonly fb = inject(NonNullableFormBuilder);
  protected readonly session = inject(Session);
  protected readonly language = language;
  protected readonly assistant = inject(Assistant);

  protected readonly options = inject(Options);
  /** La nouvelle adresse, pas encore confirmée. */
  protected readonly awaited = signal<string | null>(null);

  protected readonly role = computed(() => t(roleNames[this.session.profile()?.role ?? 'user']));
  protected readonly profile = this.fb.group({
    displayName: this.session.profile()?.displayName ?? '', accountName: this.session.profile()?.accountName ?? '',
  });
  protected readonly profileForm = new Sending();
  protected readonly password = this.fb.group({ current: '' });
  protected readonly next = newPasswordForm();
  protected readonly passwordForm = new Sending();

  private readonly twoFactorResource = httpResource<{ enabled: boolean; recoveryCodesLeft: number }>(() => '/api/me/two-factor');
  protected readonly twoFactor = latest(this.twoFactorResource);
  protected readonly twoFactorFailed = computed(() => !!this.twoFactorResource.error());

  private readonly sessionsResource = httpResource<OpenSession[]>(() => '/api/me/sessions');
  private readonly openSessions = latest(this.sessionsResource);
  protected readonly sessionsFailed = computed(() => !!this.sessionsResource.error());
  /** Celle-ci d'abord, puis les plus récentes. */
  protected readonly sessions = computed(() =>
    [...(this.openSessions() ?? [])].sort((a, b) => Number(b.current) - Number(a.current)),
  );
  protected readonly pages = localPages(this.sessions);
  protected readonly rows = computed(() =>
    this.pages.rows().map((s) => ({ ...s, ...describeBrowser(s.browser), used: ago(s.lastUsedAt, this.clock.now()), since: dateTime(s.createdAt) })),
  );

  protected async changeAddress(): Promise<void> {
    const dialog = await this.dialogs.open(AddressDialog, {});
    if (dialog.done) this.awaited.set(dialog.address);
  }

  protected saveProfile(): Promise<void> {
    const { displayName, accountName } = this.profile.getRawValue();
    return this.profileForm.run(async () => {
      const body = { displayName, accountName: this.session.isSuper() ? accountName : null };
      await firstValueFrom(this.http.put('/api/me', body));
      await this.session.reload();
    }, t('Modifications enregistrées.'));
  }

  protected savePassword(): Promise<void> {
    return this.passwordForm.run(async () => {
      const body = { current: this.password.getRawValue().current, new: chosenPassword(this.next) };
      await firstValueFrom(this.http.post('/api/me/password', body));
      this.password.reset();
      this.next.reset();
      this.sessionsResource.reload();
    }, t('Mot de passe changé.'));
  }

  protected async enable(): Promise<void> {
    const dialog = await this.dialogs.open(TwoFactorDialog, {});
    if (!dialog.done) return;
    this.twoFactorResource.reload();
    await this.dialogs.open(RecoveryCodesDialog, { codes: dialog.codes });
  }

  protected async renewCodes(): Promise<void> {
    const dialog = await this.dialogs.open(CodeDialog, {
      title: t('Nouveaux codes de secours'), label: t('Créer les codes'), url: '/api/me/two-factor/recovery-codes',
      text: t('Les anciens codes ne marcheront plus.'),
    });
    if (!dialog.done) return;
    this.twoFactorResource.reload();
    await this.dialogs.open(RecoveryCodesDialog, { codes: dialog.codes });
  }

  protected async disable(): Promise<void> {
    const dialog = await this.dialogs.open(CodeDialog, {
      title: t('Désactiver la double authentification'), label: t('Désactiver'), danger: true, url: '/api/me/two-factor/disable',
      text: t('Votre mot de passe suffira de nouveau pour entrer.'),
    });
    if (dialog.done) this.twoFactorResource.reload();
  }

  protected closeLabel(name: string): string {
    return t('Déconnecter {{name}}', { name });
  }

  protected closeOne(id: string, name: string): Promise<void> {
    return this.close(t('Déconnecter un navigateur'), t('« {{name}} » devra se reconnecter.', { name }), `/api/me/sessions/${id}`);
  }

  protected closeOthers(): Promise<void> {
    return this.close(t('Déconnecter tous les autres'), t('Seul ce navigateur restera connecté. Vos applications reliées perdent aussi leur accès.'), '/api/me/sessions');
  }

  private async close(title: string, text: string, url: string): Promise<void> {
    if (await this.dialogs.confirm(title, text, t('Déconnecter'), () => firstValueFrom(this.http.delete(url))))
      this.sessionsResource.reload();
  }
}
