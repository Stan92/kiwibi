import { TranslatePipe } from '@ngx-translate/core';
import { httpResource } from '@angular/common/http';
import { Component, effect, inject, input, output, signal, untracked } from '@angular/core';
import { latest } from '../core/latest';
import { Live } from '../core/live';
import { DeviceEvent, Page } from '../core/models';
import { EventList } from '../shared/event-list';
import { Pager } from '../shared/pager';

/** Le volet des derniers événements, qui glisse depuis la droite. Fermé, il ne demande rien au serveur. */
@Component({
  selector: 'kiwibi-events-panel',
  imports: [TranslatePipe, EventList, Pager],
  host: { class: 'kb-drawer', '[class.open]': 'open()', '[attr.inert]': "open() ? null : ''" },
  template: `
    <section aria-labelledby="events-title">
      <header>
        <i class="bi bi-bell" aria-hidden="true"></i>
        <h2 class="h3 mb-0" id="events-title">{{ 'Événements' | translate }}</h2>
        <button type="button" class="btn-close ms-auto" [attr.aria-label]="'Fermer' | translate" (click)="dismiss.emit()"></button>
      </header>
      @if (resource.error()) {
        <p class="p-3 mb-0" role="alert">{{ "Les événements n'ont pas pu être lus." | translate }}</p>
      }
      @if (list(); as page) {
        <kiwibi-events [events]="page.items" [named]="true" />
        @if (page.total) {
          <kiwibi-pager
            [label]="'événements' | translate" [current]="page.number" [total]="page.total" [size]="page.size"
            (choose)="number.set($event)"
          />
        } @else {
          <p class="p-3 mb-0 text-secondary">{{ "Aucun événement pour l'instant." | translate }}</p>
        }
      } @else if (resource.isLoading()) {
        <p class="p-3 mb-0 text-secondary">{{ 'Chargement…' | translate }}</p>
      }
    </section>
  `,
})
export class EventsPanel {
  readonly open = input.required<boolean>();
  readonly dismiss = output<void>();

  protected readonly number = signal(1);
  protected readonly resource = httpResource<Page<DeviceEvent>>(() =>
    this.open() ? { url: '/api/events', params: { page: this.number(), size: 20 } } : undefined,
  );
  // Refermé, il garde sa liste : elle ne disparaît pas pendant qu'il glisse.
  protected readonly list = latest(this.resource);

  constructor() {
    const live = inject(Live);
    effect(() => {
      if (live.changes() > 0) untracked(() => this.open() && this.resource.reload());
    });
    effect(() => {
      if (this.open()) this.number.set(1);
    });
  }
}
