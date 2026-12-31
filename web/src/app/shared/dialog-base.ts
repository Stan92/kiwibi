import { inject, signal } from '@angular/core';
import { BsModalRef } from 'ngx-bootstrap/modal';
import { errorMessage } from '../core/errors';

/** Ce que les fenêtres ont en commun : envoyer, montrer une erreur, se fermer si tout va bien. */
export abstract class DialogBase {
  private readonly window = inject(BsModalRef);

  readonly busy = signal(false);
  readonly error = signal<string | null>(null);
  /** Vrai si la fenêtre a fait ce qui était demandé, faux si elle a été abandonnée. */
  done = false;

  close(): void {
    this.window.hide();
  }

  protected async run(action: () => Promise<unknown>): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set(null);
    try {
      await action();
      this.done = true;
      this.close();
    } catch (error) {
      this.error.set(errorMessage(error));
      this.busy.set(false); // seulement ici : réussie, la fenêtre se ferme et ne doit plus rien envoyer
    }
  }
}
