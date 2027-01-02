import { Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { DeviceEvent, Page } from '../../../core/models';
import { EventList } from '../../../shared/event-list';

/** Les trois derniers événements d'aujourd'hui. */
@Component({
  selector: 'kiwibi-today-widget',
  imports: [EventList, RouterLink, TranslatePipe],
  template: `
    <div class="kb-tile-head"><i class="bi bi-clock-history" aria-hidden="true"></i><strong>{{ "Aujourd'hui" | translate }}</strong></div>
    @if (events()?.items?.length) {
      <kiwibi-events [events]="events()!.items" [named]="true" />
    } @else {
      <p class="kb-tile-empty">
        @if (events()) { {{ "Rien pour l'instant." | translate }} } @else if (failed()) { {{ "Les événements n'ont pas pu être lus." | translate }} } @else { {{ 'Chargement…' | translate }} }
      </p>
    }
    <div class="kb-tile-foot">
      <a routerLink="/problems">{{ problems() > 1 ? ('{{count}} problèmes en 24 heures' | translate: { count: problems() }) : problems() ? ('1 problème en 24 heures' | translate) : ('Aucun problème en 24 heures' | translate) }}</a>
      @if (more()) { <a routerLink="/moments">{{ 'Revoir un moment' | translate }}</a> }
    </div>
  `,
})
export class TodayWidget {
  /** Null tant que rien n'est arrivé. */
  readonly events = input.required<Page<DeviceEvent> | null>();
  readonly failed = input.required<boolean>();
  readonly problems = input.required<number>();
  protected readonly more = computed(() => (this.events()?.total ?? 0) > 3);
}
