import { httpResource } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { Clock } from '../../core/clock';
import { ago } from '../../core/format';
import { latest } from '../../core/latest';
import { refreshOnChange, reloader } from '../../core/refresh';
import { SensorMessage } from '../../core/sensors';
import { t } from '../../core/translation';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';
import { Pager } from '../../shared/pager';

interface MessagePage { items: SensorMessage[]; total: number; number: number; size: number }

/** Les messages d'un capteur, tels qu'ils sont arrivés, le dernier d'abord. */
@Component({
  imports: [DialogFrame, Pager, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="heading()" [label]="'Fermer' | translate" [closeOnly]="true" [error]="failure()" (save)="close()" (cancel)="close()">
      @if (rows().length) {
        <ul class="list-unstyled d-grid gap-3 mb-3">
          @for (row of rows(); track row.message.id) {
            <li>
              <div class="d-flex flex-wrap align-items-center gap-2 mb-1">
                <strong class="kb-code text-break">{{ row.message.topic || ('Sans adresse' | translate) }}</strong>
                @if (row.message.pasted) { <span class="badge kb-badge">{{ 'Exemple collé' | translate }}</span> }
                @if (row.message.form === 'binary') { <span class="badge kb-badge">{{ 'Données brutes' | translate }}</span> }
                <span class="small text-secondary ms-auto">{{ row.when }}</span>
              </div>
              <pre class="kb-code small bg-body-tertiary p-2 mb-0 overflow-auto" tabindex="0">{{ row.message.text || ('Message vide' | translate) }}</pre>
            </li>
          }
        </ul>
        <kiwibi-pager [label]="'messages' | translate" [current]="list()!.number" [total]="list()!.total" [size]="list()!.size" (choose)="page.set($event)" />
      } @else if (list()) {
        <p class="text-secondary mb-0">{{ 'Aucun message gardé. Ils le sont 7 jours.' | translate }}</p>
      } @else if (!failure()) {
        <p class="text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
      }
    </kiwibi-dialog>
  `,
})
export class MessagesDialog extends DialogBase {
  sensor = { id: '', name: '' };

  private readonly clock = inject(Clock);
  protected readonly page = signal(1);
  // Lu après l'ouverture de la fenêtre : « sensor » est alors posé.
  private readonly resource = httpResource<MessagePage>(() => ({ url: `/api/sensors/${this.sensor.id}/messages`, params: { page: this.page() } }));
  protected readonly list = latest(this.resource);
  protected readonly heading = computed(() => t('Messages de {{name}}', { name: this.sensor.name }));
  protected readonly failure = computed(() => (this.resource.error() ? t("Les messages n'ont pas pu être lus.") : null));
  protected readonly rows = computed(() =>
    (this.list()?.items ?? []).map((message) => ({ message, when: ago(message.at, this.clock.now()) })));

  constructor() {
    super();
    refreshOnChange(reloader(this.resource));
  }
}
