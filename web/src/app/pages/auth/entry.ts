import { inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { errorMessage } from '../../core/errors';
import { Session } from '../../core/session';

/** Ce que les pages d'entrée ont en commun. */
export abstract class Entry {
  protected readonly session = inject(Session);
  protected readonly router = inject(Router);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  protected async run(action: () => Promise<unknown>): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set(null);
    try {
      await action();
    } catch (error) {
      this.error.set(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }
}
