import { HttpClient } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Assistant } from '../../core/assistant';
import { errorMessage } from '../../core/errors';
import { AiKeyList } from '../../shared/ai-key-list';
import { OwnAi } from './own-ai';
import { TranslatePipe } from '@ngx-translate/core';

/** Les clés que le compte confie à Kiwibi pour ses fonctions d'IA. Sans clé, elles restent fermées à tous. */
@Component({
  imports: [AiKeyList, OwnAi, TranslatePipe],
  selector: 'kiwibi-ai-keys',
  host: { class: 'card', role: 'region', 'aria-labelledby': 'ai-keys-title' },
  template: `
    <div class="card-header kb-head"><h2 class="h3 mb-0" id="ai-keys-title">{{ 'Intelligence artificielle' | translate }}</h2></div>
    <div class="card-body pt-0">
      <p>{{ "Avec la clé d'un de ces services, les fonctions d'IA de Kiwibi s'ouvrent à tous les utilisateurs de ce compte. Leur usage est facturé par ce service, sur votre compte chez lui. Sans clé, elles restent fermées." | translate }}</p>
      <kiwibi-ai-key-list base="/api/ai" (changed)="assistant.status.reload()">
        <kiwibi-own-ai (changed)="assistant.status.reload()" />
      </kiwibi-ai-key-list>
      @if (assistant.status.hasValue()) {
        <div class="kb-ai-key">
          <h3 class="h6 mb-1">{{ "Commandes de l'assistant" | translate }}</h3>
          <div class="form-check">
            <input
              type="checkbox" class="form-check-input" id="auto-send-allowed" aria-describedby="auto-send-allowed-help"
              [checked]="assistant.status.value().autoSendAllowed" [disabled]="busy()" (change)="allow($any($event.target).checked)"
            />
            <label class="form-check-label" for="auto-send-allowed">{{ "Permettre l'envoi sans accord" | translate }}</label>
          </div>
          <div class="form-text" id="auto-send-allowed-help">{{ "Chaque administrateur peut alors choisir, dans « Mon compte », que les commandes qu'il demande à l'assistant partent sans attendre son accord." | translate }}</div>
          @if (allowError(); as message) {
            <p class="kb-alert mt-2 mb-0" role="alert">{{ message }}</p>
          }
        </div>
      }
    </div>
  `,
})
export class AiKeys {
  private readonly http = inject(HttpClient);

  protected readonly assistant = inject(Assistant);
  protected readonly busy = signal(false);
  protected readonly allowError = signal<string | null>(null);

  /** Pour tout le compte : l'envoi sans accord des commandes de l'assistant. */
  protected async allow(allowed: boolean): Promise<void> {
    this.busy.set(true);
    this.allowError.set(null);
    try {
      await firstValueFrom(this.http.put('/api/ai/auto-send', { allowed }));
    } catch (error) {
      this.allowError.set(errorMessage(error));
    } finally {
      this.busy.set(false);
      this.assistant.status.reload();
    }
  }
}
