import { HttpClient } from '@angular/common/http';
import { Component, inject, linkedSignal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Assistant } from '@kiwibi/core/assistant';
import { Toasts } from '@kiwibi/core/toasts';
import { AiKeyList } from '@kiwibi/shared/ai-key-list';
import { Dialogs } from '@kiwibi/shared/dialogs';
import { PasswordDialog } from '@kiwibi/shared/password-dialog';
import { locale } from '@kiwibi/core/locale';
import { t } from '@kiwibi/core/translation';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';

/** Les clés de l'assistant de l'administration et son plafond mensuel : super administrateurs seulement. */
@Component({
  imports: [AiKeyList, FormsModule, TranslatePipe],
  selector: 'kiwibi-ai-settings',
  host: { class: 'card', role: 'region', 'aria-labelledby': 'ai-settings-title' },
  template: `
    <div class="card-header kb-head"><h2 class="h3 mb-0" id="ai-settings-title">{{ 'Intelligence artificielle' | translate }}</h2></div>
    <div class="card-body pt-0">
      <p>{{ "Les clés de l'assistant de l'administration, jamais celles des clients. Son usage est facturé par le service, sur le compte de l'exploitant chez lui." | translate }}</p>
      <kiwibi-ai-key-list base="/api/ai" [forAdmin]="true" (changed)="assistant.status.reload()" />
      <div class="kb-ai-key">
        <h3 class="h6 mb-1">{{ 'Plafond mensuel' | translate }}</h3>
        <label class="form-label" for="ai-limit">{{ "Appels par mois, pour tous les collaborateurs" | translate }}</label>
        <div class="d-flex flex-wrap gap-2">
          <input
            id="ai-limit" type="number" inputmode="numeric" min="1" step="1" class="form-control kb-ai-key-field"
            aria-describedby="ai-limit-help" [(ngModel)]="limit"
          />
          <button type="button" class="btn btn-primary" (click)="saveLimit()">{{ 'Enregistrer' | translate }}</button>
        </div>
        <div class="form-text" id="ai-limit-help">{{ "Une fois atteint, l'assistant se tait jusqu'au premier jour du mois suivant." | translate }}</div>
      </div>
    </div>
  `,
})
export class AiSettings {
  /** Le bouton de l'assistant, dans la barre, apparaît ou disparaît avec la première ou la dernière clé. */
  protected readonly assistant = inject(Assistant);
  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly toasts = inject(Toasts);
  private readonly keys = viewChild.required(AiKeyList);

  /** Celui de la base, jusqu'à ce que la personne le change. */
  protected readonly limit = linkedSignal(() => this.keys().usage.value()?.limit ?? null);

  protected async saveLimit(): Promise<void> {
    const monthlyCalls = Number(this.limit());
    const dialog = await this.dialogs.open(PasswordDialog, {
      heading: t('Plafond mensuel'), label: t('Enregistrer'), passwordLabel: t('Votre mot de passe'),
      text: monthlyCalls > 1
        ? t("L'assistant de l'administration fera au plus {{count}} appels par mois.", { count: monthlyCalls.toLocaleString(locale()) })
        : t("L'assistant de l'administration fera au plus {{count}} appel par mois.", { count: monthlyCalls.toLocaleString(locale()) }),
      action: (password: string) => firstValueFrom(this.http.put('/api/ai/limit', { monthlyCalls, password })),
    });
    if (!dialog.done) return;
    this.keys().usage.reload();
    this.toasts.success(t('Plafond enregistré.'));
  }
}
