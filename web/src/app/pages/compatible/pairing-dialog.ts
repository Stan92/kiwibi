import { Component, computed, inject } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { Home, Homes, addable } from '../../core/homes';
import { refreshOnChange } from '../../core/refresh';
import { t } from '../../core/translation';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';

/** Zigbee2MQTT est déjà relié : il ne reste qu'à lui présenter l'appareil, et à attendre qu'il arrive. */
@Component({
  imports: [DialogFrame, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="'Mettez-le en appairage' | translate" [label]="'Choisir' | translate" [busy]="!ready()" (save)="home = ready(); close()" (cancel)="close()">
      <ol class="d-grid gap-2 ps-3">
        <li>{{ "Ouvrez la page de Zigbee2MQTT, et autorisez l'ajout (« Permit join »)." | translate }}</li>
        <li>{{ "Mettez l'appareil sous tension, tout près de l'antenne. Un capteur a souvent un petit bouton à tenir appuyé quelques secondes." | translate }}</li>
      </ol>
      <div class="d-flex align-items-center gap-3 pt-2" role="status">
        @if (arrived(); as text) {
          <i class="bi bi-check-circle fs-4 text-success" aria-hidden="true"></i><strong>{{ text }}</strong>
        } @else {
          <span class="spinner-border spinner-border-sm flex-shrink-0" aria-hidden="true"></span><strong>{{ 'Kiwibi attend un nouvel appareil…' | translate }}</strong>
        }
      </div>
    </kiwibi-dialog>
  `,
})
export class PairingDialog extends DialogBase {
  /** Où choisir les appareils arrivés. Null : fermée avant. */
  home: Home | null = null;

  private readonly homes = inject(Homes);
  protected readonly ready = computed(() => this.homes.all()?.find((home) => addable(home).length) ?? null);
  protected readonly arrived = computed(() => {
    const things = this.ready() ? addable(this.ready()!) : [];
    return things.length === 1 ? t('« {{name}} » est arrivé.', { name: things[0].name }) : things.length ? t('{{count}} appareils à ajouter.', { count: things.length }) : null;
  });

  constructor() {
    super();
    this.homes.reload();
    refreshOnChange(this.homes.reload, 1000);
  }
}
