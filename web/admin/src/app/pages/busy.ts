import { signal } from '@angular/core';
import { errorMessage } from '@kiwibi/core/errors';

/** Un geste à la fois, et son erreur à montrer. */
export class Busy {
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);

  async run(action: () => Promise<unknown>): Promise<void> {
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
