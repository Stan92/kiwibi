import { Component, inject } from '@angular/core';
import { BsModalRef } from 'ngx-bootstrap/modal';
import { Order, Values } from '../../core/catalog';
import { OrderControl } from '../devices/order-control';
import { TranslatePipe } from '@ngx-translate/core';

/**
 * Un réglage trop haut pour une carte du tableau de bord (un message, un dessin…) : il s'ouvre ici, et la fenêtre se
 * ferme une fois l'ordre parti. Pas de cadre commun : son formulaire est celui de l'ordre.
 */
@Component({
  imports: [OrderControl, TranslatePipe],
  template: `
    <div class="modal-header">
      <h2 class="modal-title h3" id="dialog-title">{{ heading }}</h2>
      <button type="button" class="btn-close" [attr.aria-label]="'Fermer' | translate" (click)="window.hide()"></button>
    </div>
    <div class="modal-body">
      <kiwibi-order [order]="order!" [device]="device" [state]="state" [bare]="true" [disabled]="disabled" [send]="go" />
    </div>
  `,
})
export class FavoriteDialog {
  protected readonly window = inject(BsModalRef);

  heading = '';
  order: Order | null = null;
  device: string | null = null;
  state: Values = {};
  disabled = false;
  send: (order: Order, data: Values) => Promise<boolean> = async () => false;

  protected readonly go = async (order: Order, data: Values): Promise<boolean> => {
    const sent = await this.send(order, data);
    if (sent) this.window.hide();
    return sent;
  };
}
