import { Component, DestroyRef, ElementRef, computed, effect, inject, viewChild } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import * as L from 'leaflet';
import { MapBase, pin, toLatLng } from '../../../core/map';
import { Place } from '../../../core/models';
import { Park } from '../../../core/park';
import { t } from '../../../core/translation';

/** Les lieux sur une carte, à regarder seulement : elle ne bouge pas sous le doigt qui fait défiler la page. La toucher l'ouvre en grand. */
@Component({
  selector: 'kiwibi-map-widget',
  imports: [RouterLink, TranslatePipe],
  template: `
    <a class="kb-tile-map" routerLink="/map" [attr.aria-label]="'La carte de mes lieux. {{places}}' | translate: { places: spoken() }">
      <div #box class="kb-map" aria-hidden="true"></div>
    </a>
  `,
})
export class MapWidget {
  private readonly base = inject(MapBase);
  private readonly park = inject(Park);
  private readonly box = viewChild.required<ElementRef<HTMLElement>>('box');
  private readonly placed = computed(() => (this.park.places() ?? []).filter((p) => p.position).map((place) => ({ place, name: nameOf(place) })),
    // Relus à chaque mesure : la carte ne se redessine que si un lieu a changé.
    { equal: (a, b) => JSON.stringify(a) === JSON.stringify(b) });
  protected readonly spoken = computed(() => this.placed().map((one) => one.name).join(' ; '));

  private map: L.Map | null = null;
  private readonly pins = L.layerGroup();

  constructor() {
    let observer: ResizeObserver | undefined;
    effect(() => {
      if (!this.base.settings()) return;
      if (!this.map) {
        this.map = L.map(this.box().nativeElement, this.base.options({
          dragging: false, touchZoom: false, scrollWheelZoom: false, doubleClickZoom: false, boxZoom: false, keyboard: false, zoomControl: false,
          zoomAnimation: false, fadeAnimation: false,
        }));
        this.map.attributionControl.setPrefix(false);
        this.pins.addTo(this.map);
        observer = new ResizeObserver(() => this.show());
        observer.observe(this.box().nativeElement);
      }
      this.pins.clearLayers();
      for (const { place, name } of this.placed()) {
        pin(place.position!, { category: 'other', icon: 'bi-house', color: 'humidity' }, name, place.offline > 0, { interactive: false, keyboard: false }).addTo(this.pins);
      }
      this.show();
    });
    inject(DestroyRef).onDestroy(() => {
      observer?.disconnect();
      this.map?.remove();
    });
  }

  /** Tous les lieux dans le cadre. */
  private show(): void {
    const points = this.placed().map(({ place }) => toLatLng(place.position!));
    this.map!.invalidateSize({ animate: false });
    if (points.length) this.map!.fitBounds(L.latLngBounds(points), { maxZoom: 14, padding: [30, 30], animate: false });
  }
}

const nameOf = (place: Place): string => (place.offline ? t('{{name}}, {{count}} hors ligne', { name: place.name, count: place.offline }) : place.name);
