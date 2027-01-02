import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, inject, input, model, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { errorMessage } from '../../core/errors';
import { latest } from '../../core/latest';
import { t } from '../../core/translation';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';

/** Les prochains capteurs d'un modèle se qualifient tout seuls, ou attendent un accord. Enregistré dès qu'on y touche. */
@Component({
  selector: 'kiwibi-auto-model',
  imports: [TranslatePipe],
  template: `
    <div class="form-check form-switch">
      <input [id]="fieldId()" class="form-check-input" type="checkbox" role="switch" [checked]="auto()" [disabled]="busy()" (change)="save($any($event.target))" />
      <label class="form-check-label" [for]="fieldId()">{{ name() }}</label>
    </div>
    <p class="form-text mb-0">
      {{ auto() ? ('Vous serez prévenu de chaque ajout. Un capteur qui envoie autre chose attendra toujours votre accord.' | translate) : ('Aujourd\\'hui, chaque nouveau capteur attend votre accord, avec ces réglages déjà remplis.' | translate) }}
    </p>
    @if (error(); as message) { <p class="text-danger mb-0" role="alert">{{ message }}</p> }
  `,
})
export class AutoModel {
  readonly relayId = input.required<string>();
  readonly model = input.required<string>();
  readonly auto = model.required<boolean>();
  readonly fieldId = input('auto-model');

  private readonly http = inject(HttpClient);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly name = computed(() => t('Qualifier tout seuls les prochains « {{model}} »', { model: this.model() }));

  protected async save(field: HTMLInputElement): Promise<void> {
    const auto = field.checked;
    this.busy.set(true);
    this.error.set(null);
    try {
      await firstValueFrom(this.http.put(`/api/relays/${this.relayId()}/models`, { name: this.model(), auto }));
      this.auto.set(auto);
    } catch (error) {
      field.checked = !auto;
      this.error.set(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }
}

/** Derrière un serveur LoRaWAN : les modèles dont les nouveaux capteurs se qualifient tout seuls. */
@Component({
  imports: [AutoModel, DialogFrame, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="'Nouveaux capteurs' | translate" [label]="'Terminé' | translate" [closeOnly]="true" (save)="close()" (cancel)="close()">
      @if (models(); as all) {
        @for (one of all; track one.name; let i = $index) {
          <kiwibi-auto-model class="d-block mb-3" [fieldId]="'auto-' + i" [relayId]="relay.id" [model]="one.name" [auto]="one.auto" />
        } @empty {
          <p class="mb-0">{{ "Qualifiez d'abord un capteur : vous pourrez ensuite laisser entrer seuls les prochains du même modèle. Il faut que ce serveur annonce le modèle de ses capteurs." | translate }}</p>
        }
      } @else if (failed()) { <p class="mb-0">{{ failed() }}</p> }
      @else { <p class="text-secondary mb-0">{{ 'Chargement…' | translate }}</p> }
    </kiwibi-dialog>
  `,
})
export class RelayModelsDialog extends DialogBase {
  relay = { id: '' };

  private readonly resource = httpResource<{ name: string; sensors: number; auto: boolean }[]>(() => `/api/relays/${this.relay.id}/models`);
  protected readonly models = latest(this.resource);
  protected readonly failed = computed(() => (this.resource.error() ? errorMessage(this.resource.error()) : null));
}
