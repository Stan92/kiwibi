import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, inject, output, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { errorMessage } from '../../core/errors';
import { locale } from '../../core/locale';
import { Session } from '../../core/session';
import { t } from '../../core/translation';
import { AccountName } from '../../shared/account-name';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';
import { Dialogs } from '../../shared/dialogs';
import { PasswordDialog } from '../../shared/password-dialog';

interface OwnAiView {
  url: string;
  model: string;
  /** La clé n'est jamais relue : on sait seulement qu'il y en a une. */
  hasKey: boolean;
  setAt: string;
  setBy: string | null;
  refusedAt: string | null;
}
interface OwnAiSettings {
  own: OwnAiView | null;
  /** Kiwibi est installé chez son client : les adresses de son réseau sont permises. */
  privateAddresses: boolean;
}

/** Choisir l'IA du compte : son adresse, sa clé s'il en faut une, puis un des modèles qu'elle annonce. */
@Component({
  imports: [AccountName, ReactiveFormsModule, DialogFrame, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="heading" [label]="label()" [busy]="busy()" [error]="error()" (save)="save()" (cancel)="close()">
      <form [formGroup]="form" (submit)="$event.preventDefault()">
        <label class="form-label" for="own-ai-url">{{ 'Adresse du service' | translate }}</label>
        <input
          id="own-ai-url" type="text" inputmode="url" class="form-control" formControlName="url" autocomplete="off" autocapitalize="off"
          spellcheck="false" placeholder="https://ia.example.com/v1" aria-describedby="own-ai-url-help" (input)="forget()"
        />
        <div class="form-text mb-3" id="own-ai-url-help">
          @if (privateAddresses) {
            {{ "Celle où il répond comme OpenAI. Elle finit souvent par /v1." | translate }}
          } @else {
            {{ "Celle où il répond comme OpenAI. Elle finit souvent par /v1. Elle doit être joignable depuis Internet, en https://." | translate }}
          }
        </div>
        <label class="form-label" for="own-ai-key">{{ 'Clé, si ce service en demande une' | translate }}</label>
        <input
          id="own-ai-key" type="password" class="form-control" formControlName="key" autocomplete="new-password" spellcheck="false"
          [attr.aria-describedby]="current?.hasKey ? 'own-ai-key-help' : null" (input)="forget()"
        />
        @if (current?.hasKey) {
          <div class="form-text" id="own-ai-key-help">{{ "Laissez vide pour garder la clé actuelle. Elle est oubliée si l'adresse change." | translate }}</div>
        }
        @if (models(); as names) {
          <label class="form-label mt-3" for="own-ai-model">{{ 'Modèle' | translate }}</label>
          @if (names.length) {
            <select id="own-ai-model" class="form-select" formControlName="model" aria-describedby="own-ai-model-help">
              @for (name of names; track name) {
                <option [value]="name">{{ name }}</option>
              }
            </select>
          } @else {
            <input id="own-ai-model" type="text" class="form-control" formControlName="model" autocomplete="off" spellcheck="false" aria-describedby="own-ai-model-help" />
          }
          <div class="form-text mb-3" id="own-ai-model-help">{{ "Il doit savoir appeler des outils et accepter au moins 32 000 jetons. Kiwibi l'essaie avant de l'enregistrer, avec un texte inventé." | translate }}</div>
          <kiwibi-account-name [email]="session.profile()?.email" />
          <label class="form-label" for="own-ai-password">{{ 'Votre mot de passe Kiwibi' | translate }}</label>
          <input id="own-ai-password" type="password" class="form-control" formControlName="password" autocomplete="current-password" />
        }
        @if (busy()) {
          <p class="mt-3 mb-0" role="status">
            @if (models()) { {{ "Essai du modèle. Il peut durer près d'une minute." | translate }} } @else { {{ 'Recherche des modèles…' | translate }} }
          </p>
        }
      </form>
    </kiwibi-dialog>
  `,
})
export class OwnAiDialog extends DialogBase {
  current: OwnAiView | null = null;
  privateAddresses = false;
  protected readonly heading = t('Votre propre IA');

  private readonly http = inject(HttpClient);
  protected readonly session = inject(Session);
  protected readonly form = inject(NonNullableFormBuilder).group({ url: '', key: '', model: '', password: '' });
  /** Null tant que l'adresse n'a pas répondu. Vide : elle répond, mais n'annonce aucun modèle. */
  protected readonly models = signal<string[] | null>(null);
  protected readonly label = computed(() => (this.models() ? t('Essayer et enregistrer') : t('Chercher les modèles')));

  ngOnInit(): void {
    if (this.current) this.form.patchValue({ url: this.current.url, model: this.current.model });
  }

  /** L'adresse ou la clé change : les modèles trouvés ne valent plus. */
  protected forget(): void {
    this.models.set(null);
  }

  /** Vide, la clé déjà gardée reste ; sans clé gardée, il n'y en a pas. */
  private request() {
    const { url, key } = this.form.getRawValue();
    return { url, key: key.trim() || (this.current?.hasKey ? null : '') };
  }

  protected save(): Promise<void> {
    return this.models() ? this.run(() => firstValueFrom(this.http.put('/api/ai/own', { ...this.request(), model: this.form.getRawValue().model, password: this.form.getRawValue().password }))) : this.look();
  }

  private async look(): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set(null);
    try {
      const found = await firstValueFrom(this.http.post<{ url: string; models: string[] }>('/api/ai/own/models', this.request()));
      const { model } = this.form.getRawValue();
      this.form.patchValue({ url: found.url, model: found.models.includes(model) ? model : (found.models[0] ?? model) });
      this.models.set(found.models);
    } catch (error) {
      this.error.set(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }
}

/** L'IA du compte : un service choisi par lui, à l'adresse qu'il donne. En place, elle est la seule à répondre. */
@Component({
  imports: [TranslatePipe],
  selector: 'kiwibi-own-ai',
  template: `
    @if (settings.error()) {
      <p role="alert">{{ "Votre propre IA n'a pas pu être lue." | translate }}</p>
    } @else if (settings.hasValue()) {
      <div class="kb-ai-key">
        <h3 class="h6 mb-1">{{ 'Votre propre IA' | translate }}</h3>
        @if (settings.value().own; as own) {
          <p class="mb-2">
            <span class="kb-state" [class.off]="own.refusedAt">@if (own.refusedAt) { {{ 'Clé refusée' | translate }} } @else { {{ 'En service' | translate }} }</span>
            <span class="ms-2 text-break">{{ own.model }}</span>
            <span class="d-block small text-secondary text-break">{{ own.url }}</span>
            <span class="d-block small text-secondary">{{ checkedText(own) }}</span>
          </p>
          @if (own.refusedAt) {
            <p class="kb-alert">{{ "Ce service n'accepte plus la clé : les fonctions d'IA sont fermées. Changez la clé, ou retirez cette IA." | translate }}</p>
          }
          <p class="mb-2">{{ "Elle est la seule à répondre : rien ne part chez Claude ni OpenAI, même si elle est en panne. Leurs clés, s'il y en a, sont gardées sans servir. La dictée est retirée aussi : certains navigateurs envoient la voix à leur éditeur." | translate }}</p>
          <div class="d-flex flex-wrap gap-2">
            <button type="button" class="btn btn-primary" (click)="edit()">{{ 'Changer' | translate }}</button>
            <button type="button" class="btn btn-plain" [attr.aria-label]="'Retirer votre propre IA' | translate" (click)="remove()">{{ 'Retirer' | translate }}</button>
          </div>
        } @else {
          <p class="mb-2">{{ "Un service qui parle comme OpenAI, à l'adresse de votre choix : Ollama, vLLM, Mistral… Vos données ne vont alors que chez lui." | translate }}</p>
          <button type="button" class="btn btn-plain" (click)="edit()">{{ 'Utiliser votre propre IA' | translate }}</button>
        }
      </div>
    }
  `,
})
export class OwnAi {
  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);

  readonly changed = output();
  protected readonly settings = httpResource<OwnAiSettings>(() => '/api/ai/own');

  protected checkedText(own: OwnAiView): string {
    const date = new Date(own.setAt).toLocaleDateString(locale());
    return own.setBy ? t('Essayée le {{date}}, par {{person}}', { date, person: own.setBy }) : t('Essayée le {{date}}', { date });
  }

  private refresh(done: boolean): void {
    if (!done) return;
    this.settings.reload();
    this.changed.emit();
  }

  protected async edit(): Promise<void> {
    const { own, privateAddresses } = this.settings.value()!;
    this.refresh((await this.dialogs.open(OwnAiDialog, { current: own, privateAddresses })).done);
  }

  protected async remove(): Promise<void> {
    const dialog = await this.dialogs.open(PasswordDialog, {
      heading: t('Retirer votre propre IA'), label: t('Retirer'), danger: true,
      text: t("Kiwibi oubliera son adresse et sa clé. Si ce compte a une clé Claude ou OpenAI, les questions partiront de nouveau chez ce service ; sinon, les fonctions d'IA se fermeront."),
      action: (password: string) => firstValueFrom(this.http.post('/api/ai/own/remove', { password })),
    });
    this.refresh(dialog.done);
  }
}
