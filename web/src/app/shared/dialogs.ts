import { Injectable, Type, effect, inject } from '@angular/core';
import { BsModalService } from 'ngx-bootstrap/modal';
import { Confirm } from './confirm';
import { SIGNED_IN } from './signed-in';

@Injectable({ providedIn: 'root' })
export class Dialogs {
  private readonly modals = inject(BsModalService);
  private readonly signedIn = inject(SIGNED_IN, { optional: true });

  constructor() {
    // Une session finie ne laisse pas une fenêtre ouverte sur la page de connexion.
    effect(() => {
      if (this.signedIn && !this.signedIn()) this.modals.hide();
    });
  }

  /** Ouvre une fenêtre, et rend son contenu une fois qu'elle est fermée. « wide » : de quoi poser deux colonnes. */
  open<T extends object>(content: Type<T>, state: Partial<T>, wide = false): Promise<T> {
    const window = this.modals.show(content, {
      initialState: state,
      // Un clic à côté ne doit pas faire perdre une saisie.
      ignoreBackdropClick: true,
      class: `modal-dialog-centered modal-dialog-scrollable${wide ? ' modal-lg' : ''}`,
      ariaLabelledBy: 'dialog-title',
    });
    return new Promise((resolve) => window.onHidden!.subscribe(() => resolve(window.content!)));
  }

  /** Demande confirmation, puis exécute. Rend vrai si c'est fait. */
  async confirm(title: string, text: string, label: string, action: () => Promise<unknown>) {
    return (await this.open(Confirm, { title, text, label, action })).done;
  }
}
