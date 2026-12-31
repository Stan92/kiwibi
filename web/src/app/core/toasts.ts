import { Injectable, signal } from '@angular/core';

/** Un geste proposé dans le message même, comme « Annuler ». */
export interface ToastAction {
  label: string;
  run: () => unknown;
}

export interface Toast {
  id: number;
  text: string;
  failed: boolean;
  action?: ToastAction;
}

/** Les messages brefs qui disent ce qu'est devenu un geste : réussi, ou pourquoi il a échoué. */
@Injectable({ providedIn: 'root' })
export class Toasts {
  /** Un succès se lit d'un coup d'œil ; un échec porte une raison qu'il faut avoir le temps de lire. */
  static readonly successMs = 4_000;
  static readonly failureMs = 12_000;
  /** Le temps de lire, puis de cliquer sur le geste proposé. */
  static readonly actionMs = 8_000;

  readonly items = signal<Toast[]>([]);
  private next = 1;

  success(text: string): void {
    this.show(text, false, Toasts.successMs);
  }

  failure(text: string): void {
    this.show(text, true, Toasts.failureMs);
  }

  /** Un succès et le geste qui va avec : « Annuler » une mise à la corbeille, « Voir » ce qui vient d'être créé. */
  offer(text: string, action: ToastAction): void {
    this.show(text, false, Toasts.actionMs, action);
  }

  /** Le geste du message, une seule fois : le message se ferme aussitôt. */
  run(toast: Toast): void {
    this.dismiss(toast.id);
    toast.action?.run();
  }

  dismiss(id: number): void {
    this.items.update((items) => items.filter((toast) => toast.id !== id));
  }

  private show(text: string, failed: boolean, lifetime: number, action?: ToastAction): void {
    const id = this.next++;
    // Trois au plus : une rafale de réglages ne doit pas couvrir l'écran.
    this.items.update((items) => [...items.slice(-2), { id, text, failed, action }]);
    setTimeout(() => this.dismiss(id), lifetime);
  }
}
