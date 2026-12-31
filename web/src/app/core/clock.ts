import { Injectable, signal } from '@angular/core';

/** L'heure, rafraîchie toutes les cinq secondes, pour les « il y a 12 s ». */
@Injectable({ providedIn: 'root' })
export class Clock {
  private readonly time = signal(Date.now());
  readonly now = this.time.asReadonly();

  constructor() {
    setInterval(() => this.time.set(Date.now()), 5000);
  }
}
