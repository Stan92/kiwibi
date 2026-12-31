import { DOCUMENT, Injectable, inject, signal } from '@angular/core';

/** Ce que Chrome, Edge et Android envoient quand l'application peut être installée. */
interface InstallOffer extends Event {
  prompt(): Promise<unknown>;
}

/** Mettre Kiwibi sur l'écran d'accueil, comme une application. */
@Injectable({ providedIn: 'root' })
export class Install {
  private readonly window = inject(DOCUMENT).defaultView!;
  private readonly offer = signal<InstallOffer | null>(null);

  /** Vrai si le navigateur propose l'installation d'un bouton. Safari ne le fait jamais : il faut passer par son menu. */
  readonly available = signal(false);
  /** Kiwibi est ouvert comme une application, pas dans un onglet. */
  readonly installed = signal(
    this.window.matchMedia('(display-mode: standalone)').matches || (this.window.navigator as { standalone?: boolean }).standalone === true,
  );
  /** Un iPhone ou un iPad : l'installation se fait par « Partager », et les notifications ne marchent qu'après. */
  readonly apple = /iPhone|iPad|iPod/.test(this.window.navigator.userAgent)
    || (this.window.navigator.userAgent.includes('Macintosh') && this.window.navigator.maxTouchPoints > 1);

  /** À appeler au démarrage : l'offre n'est faite qu'une fois, souvent avant que la page du compte soit ouverte. */
  listen(): void {
    this.window.addEventListener('beforeinstallprompt', (event) => {
      event.preventDefault();
      this.offer.set(event as InstallOffer);
      this.available.set(true);
    });
    this.window.addEventListener('appinstalled', () => {
      this.available.set(false);
      this.installed.set(true);
    });
  }

  async install(): Promise<void> {
    await this.offer()?.prompt();
    this.offer.set(null);
    this.available.set(false);
  }
}
