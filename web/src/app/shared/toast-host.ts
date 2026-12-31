import { TranslatePipe } from '@ngx-translate/core';
import { Component, inject } from '@angular/core';
import { Toasts } from '../core/toasts';

/** L'endroit où paraissent les messages brefs : en haut sur téléphone, en bas à droite sur un écran large. */
@Component({
  selector: 'kiwibi-toasts',
  imports: [TranslatePipe],
  template: `
    <div class="kb-toasts" aria-live="polite">
      @for (toast of toasts.items(); track toast.id) {
        <div class="kb-toast" [class.failed]="toast.failed" [attr.role]="toast.failed ? 'alert' : 'status'">
          <i class="bi" [class]="toast.failed ? 'bi-exclamation-triangle' : 'bi-check-circle'" aria-hidden="true"></i>
          <span class="flex-grow-1 text-break">{{ toast.text }}</span>
          @if (toast.action; as action) {
            <button type="button" class="btn btn-sm btn-plain fw-semibold" (click)="toasts.run(toast)">{{ action.label }}</button>
          }
          <button type="button" class="btn-close" [attr.aria-label]="'Fermer' | translate" (click)="toasts.dismiss(toast.id)"></button>
        </div>
      }
    </div>
  `,
})
export class ToastHost {
  protected readonly toasts = inject(Toasts);
}
