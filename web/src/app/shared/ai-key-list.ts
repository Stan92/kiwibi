import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, inject, input, output } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { providerNames } from '../core/assistant';
import { Dialogs } from './dialogs';
import { PasswordDialog } from './password-dialog';
import { locale } from '../core/locale';
import { t } from '../core/translation';
import { TranslatePipe } from '@ngx-translate/core';

/** Une clé enregistrée, sans elle : ses derniers caractères suffisent à la reconnaître. */
interface AiKey {
  provider: string;
  hint: string;
  setAt: string;
  setBy: string | null;
  /** Depuis quand le service n'en veut plus. */
  refusedAt: string | null;
}

/** La consommation du mois. */
export interface AiUsage {
  calls: number;
  limit: number | null;
  providers: { provider: string; calls: number; inputTokens: number; outputTokens: number }[];
}

const providers = [
  { code: 'anthropic', name: 'Claude (Anthropic)', where: 'platform.claude.com' },
  { code: 'openai', name: 'OpenAI', where: 'platform.openai.com' },
];

/**
 * Les clés des services d'IA et la consommation du mois, communes à Kiwibi (celles d'un compte) et à son administration
 * (celles de son assistant). Les adresses sont les mêmes sous « base ».
 */
@Component({
  imports: [TranslatePipe],
  selector: 'kiwibi-ai-key-list',
  template: `
    @if (list.error()) {
      <p class="mb-0" role="alert">{{ "Les clés n'ont pas pu être lues." | translate }}</p>
    }
    @for (row of rows(); track row.code) {
      <div class="kb-ai-key">
        <h3 class="h6 mb-1">{{ row.name }}</h3>
        @if (row.key; as key) {
          <p class="mb-2">
            <span class="kb-state" [class.off]="key.refusedAt">@if (key.refusedAt) { {{ 'Clé refusée' | translate }} } @else { {{ 'Clé enregistrée' | translate }} }</span>
            <span class="ms-2">{{ 'finit par' | translate }} <code>{{ key.hint }}</code></span>
            <span class="d-block small text-secondary">{{ checkedText(row.since, key.setBy) }}</span>
          </p>
          @if (key.refusedAt) {
            <p class="kb-alert">{{ "{{name}} ne l'accepte plus : elle ne sert plus. Remplacez-la, ou retirez-la." | translate: { name: row.name } }}</p>
          }
        } @else {
          <p class="mb-2"><span class="kb-state off">{{ 'Aucune clé' | translate }}</span></p>
        }
        <label class="form-label" [for]="'ai-key-' + row.code">@if (row.key) { {{ 'Nouvelle clé' | translate }} } @else { {{ 'Clé API' | translate }} }</label>
        <div class="d-flex flex-wrap gap-2">
          <!-- Jamais préremplie : la clé enregistrée ne revient pas du serveur. -->
          <input
            #field [id]="'ai-key-' + row.code" type="password" class="form-control kb-ai-key-field" autocomplete="new-password"
            spellcheck="false" [attr.aria-describedby]="'ai-key-help-' + row.code"
          />
          <button type="button" class="btn btn-primary" (click)="save(row.code, row.name, field)">@if (row.key) { {{ 'Remplacer' | translate }} } @else { {{ 'Enregistrer' | translate }} }</button>
          @if (row.key) {
            <button type="button" class="btn btn-plain" [attr.aria-label]="removeLabel(row.name)" (click)="remove(row.code, row.name)">{{ 'Retirer' | translate }}</button>
          }
        </div>
        <div class="form-text" [id]="'ai-key-help-' + row.code" >{{ 'Elle se crée sur {{site}}. Kiwibi la vérifie, la chiffre et ne la montre plus.' | translate: { site: row.where } }}</div>
      </div>
    }
    <!-- D'autres façons de répondre : l'IA d'un compte. -->
    <ng-content />
    @if (usage.hasValue() && usage.value(); as month) {
      @if (month.calls || rows()[0].key || rows()[1].key) {
        <div class="kb-ai-key">
          <h3 class="h6 mb-1">{{ 'Consommation de ce mois' | translate }}</h3>
          <p class="mb-1">{{ callsText(month) }}</p>
          @for (row of month.providers; track row.provider) {
            <p class="mb-0 small text-secondary">
              {{ providerLine(row) }}
            </p>
          }
          <div class="form-text">{{ 'Une question demande souvent deux ou trois appels. Le service compte et facture les jetons.' | translate }}</div>
        </div>
      }
    }
  `,
})
export class AiKeyList {
  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);

  /** « /api/ai » : les clés sous « /keys », la consommation sous « /usage ». */
  readonly base = input.required<string>();
  /** À qui servira la clé : les membres d'un compte, ou les collaborateurs de l'administration. */
  readonly forAdmin = input(false);
  /** Une clé a été posée ou retirée. */
  readonly changed = output();

  protected readonly list = httpResource<AiKey[]>(() => `${this.base()}/keys`);
  readonly usage = httpResource<AiUsage>(() => `${this.base()}/usage`);
  protected readonly rows = computed(() =>
    providers.map((provider) => {
      const key = this.list.value()?.find((k) => k.provider === provider.code);
      return { ...provider, key, since: key && new Date(key.setAt).toLocaleDateString(locale()) };
    }),
  );

  private count(value: number): string {
    return value.toLocaleString(locale());
  }

  protected checkedText(since: string | undefined, by: string | null): string {
    return by ? t('Vérifiée le {{date}}, par {{person}}', { date: since, person: by }) : t('Vérifiée le {{date}}', { date: since });
  }

  protected removeLabel(name: string): string {
    return t('Retirer la clé {{name}}', { name });
  }

  /** « 12 appels sur 2 000 au plus ». */
  protected callsText(month: AiUsage): string {
    const calls = this.callCount(month.calls);
    return month.limit ? t('{{calls}} sur {{limit}} au plus', { calls, limit: this.count(month.limit) }) : calls;
  }

  protected providerLine(row: AiUsage['providers'][number]): string {
    return t('{{provider}} : {{calls}}, {{read}} jetons lus, {{written}} écrits', { provider: row.provider === 'own' ? t('Votre propre IA') : providerNames[row.provider], calls: this.callCount(row.calls), read: this.count(row.inputTokens), written: this.count(row.outputTokens) });
  }

  private callCount(calls: number): string {
    return calls > 1 ? t('{{count}} appels', { count: this.count(calls) }) : calls ? t('{{count}} appel', { count: this.count(calls) }) : t('aucun appel');
  }

  private refresh(): void {
    this.list.reload();
    this.changed.emit();
  }

  /** Le mot de passe demandé : celui de Kiwibi (le libellé par défaut), ou celui de l'administration. */
  private passwordLabel(): { passwordLabel?: string } {
    return this.forAdmin() ? { passwordLabel: t('Votre mot de passe') } : {};
  }

  protected async save(provider: string, name: string, field: HTMLInputElement): Promise<void> {
    const key = field.value.trim();
    if (!key) return field.focus();
    const text = this.forAdmin()
      ? t("L'administration va vérifier cette clé auprès de {{name}}, puis s'en servir pour l'assistant de tous les collaborateurs.", { name })
      : t("Kiwibi va vérifier cette clé auprès de {{name}}, puis s'en servir pour les fonctions d'IA de tous les utilisateurs du compte.", { name });
    const dialog = await this.dialogs.open(PasswordDialog, {
      heading: t('Clé {{name}}', { name }), label: t('Enregistrer'), text, ...this.passwordLabel(),
      action: (password: string) => firstValueFrom(this.http.put(`${this.base()}/keys/${provider}`, { key, password })),
    });
    if (!dialog.done) return;
    field.value = '';
    this.refresh();
  }

  protected async remove(provider: string, name: string): Promise<void> {
    const dialog = await this.dialogs.open(PasswordDialog, {
      heading: t('Retirer la clé {{name}}', { name }), label: t('Retirer'), danger: true, ...this.passwordLabel(),
      text: t("Kiwibi oubliera cette clé. Elle reste valable chez {{name}} : pour l'annuler, supprimez-la aussi là-bas.", { name }),
      action: (password: string) => firstValueFrom(this.http.post(`${this.base()}/keys/${provider}/remove`, { password })),
    });
    if (dialog.done) this.refresh();
  }
}
