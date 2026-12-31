import { Component, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { Catalog } from '../core/catalog';
import { DeviceElement } from '../core/elements';
import { describe } from '../core/events';
import { dateTime } from '../core/format';
import { DeviceEvent } from '../core/models';
import { Park } from '../core/park';
import { Swatch } from './swatch';

/** Des événements, du plus récent au plus ancien. */
@Component({
  selector: 'kiwibi-events',
  imports: [RouterLink, Swatch, TranslatePipe],
  template: `
    <ul class="kb-events">
      @for (row of rows(); track row.event.id) {
        <li>
          <i class="bi" [class]="row.icon" [class.alert-icon]="row.alert" aria-hidden="true"></i>
          <div class="kb-shrink">
            @if (named()) {
              <a class="kb-name text-break" [routerLink]="['/devices', row.event.deviceId]">{{ row.event.deviceName }}</a>
            }
            <div>
              {{ row.text }}
              @if (row.color) {
                <kiwibi-swatch [color]="row.color" />
              }
            </div>
            @if (row.detail) {
              <div class="small text-secondary text-break">{{ row.detail }}</div>
            }
            @if (named()) {
              <div class="small text-secondary"><i class="bi bi-geo-alt" aria-hidden="true"></i> {{ row.place }}</div>
            }
          </div>
          <div class="kb-event-end small text-secondary">
            <a routerLink="/moments" [queryParams]="{ device: row.event.deviceId, at: row.event.at }" [attr.aria-label]="'Revoir ce moment, {{time}}' | translate: { time: row.at }">
              <time [attr.datetime]="row.event.at">{{ row.at }}</time>
            </a>
            @if (row.status) {
              <span [class.kb-event-failed]="row.alert">{{ row.status }}</span>
            }
          </div>
        </li>
      }
    </ul>
  `,
})
export class EventList {
  private readonly catalog = inject(Catalog);
  private readonly park = inject(Park);
  readonly events = input.required<DeviceEvent[]>();
  /** Montre aussi l'appareil et son lieu. */
  readonly named = input(false);
  /** Les objets derrière la carte, pour nommer une ampoule. Ailleurs que sur sa page, elle est nommée par son identifiant. */
  readonly elements = input<DeviceElement[]>([]);

  protected readonly rows = computed(() =>
    this.events().map((event) => ({
      event,
      ...describe(event, this.catalog.of(event.deviceId), {
        elements: this.elements(), kinds: this.catalog.contractOf(event.deviceId)?.kinds ?? [],
      }), at: dateTime(event.at), place: this.park.placeName(event.placeId),
    })),
  );
}
