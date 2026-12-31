import { Component, input, signal } from '@angular/core';
import { errorMessage } from '../../core/errors';

/** L'envoi d'un formulaire de la page : en cours, refusé ou fait. */
export class Sending {
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);
  readonly done = signal<string | null>(null);

  async run(action: () => Promise<unknown>, done: string): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set(null);
    this.done.set(null);
    try {
      await action();
      this.done.set(done);
    } catch (error) {
      this.error.set(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }
}

@Component({
  selector: 'kiwibi-outcome',
  template: `
    @if (error(); as message) {
      <div class="kb-alert mb-3" role="alert"><i class="bi bi-exclamation-triangle" aria-hidden="true"></i>{{ message }}</div>
    }
    <div role="status">
      @if (done(); as message) {
        <p><i class="bi bi-check-lg me-1" aria-hidden="true"></i>{{ message }}</p>
      }
    </div>
  `,
})
export class Outcome {
  readonly error = input.required<string | null>();
  readonly done = input.required<string | null>();
}
