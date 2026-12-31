import { HttpClient } from '@angular/common/http';
import { DOCUMENT, DestroyRef, Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Session } from './session';

/** Un geste de plus dans ce délai n'apprend rien au serveur, qui compte les absences en heures. */
const rest = 5 * 60_000;

/**
 * Dit au serveur que la personne est là : la page vient de s'ouvrir devant elle, elle y revient, ou elle y touche.
 * Jamais pour une page restée ouverte qui se relit seule.
 */
@Injectable()
export class Visits {
  private readonly http = inject(HttpClient);
  private readonly session = inject(Session);
  private readonly document = inject(DOCUMENT);
  private last = 0;

  private readonly count = signal(0);
  /** Augmente à chaque visite notée. Zéro : le serveur ne sait pas encore si elle revient d'une absence. */
  readonly noted = this.count.asReadonly();

  constructor() {
    const come = () => void this.note();
    const events = ['visibilitychange', 'pointerdown', 'keydown'];
    for (const event of events) this.document.addEventListener(event, come, { passive: true });
    inject(DestroyRef).onDestroy(() => events.forEach((event) => this.document.removeEventListener(event, come)));
    come();
  }

  private async note(): Promise<void> {
    // Un collaborateur en assistance n'est pas la personne.
    if (this.document.visibilityState !== 'visible' || !this.session.member() || Date.now() - this.last < rest) return;
    const before = this.last;
    this.last = Date.now();
    try {
      await firstValueFrom(this.http.post('/api/me/visits', null));
      this.count.update((count) => count + 1);
    } catch {
      this.last = before; // le prochain geste réessaiera
    }
  }
}
