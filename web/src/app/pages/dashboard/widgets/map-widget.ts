import { Component, DestroyRef, ElementRef, computed, effect, inject, viewChild } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import * as L from 'leaflet';
import { MapBase, pin, toLatLng } from '../../../core/map';
import { Place } from '../../../core/models';
import { Park } from '../../../core/park';
import { t } from '../../../core/translation';

/**
 * Les lieux sur une carte que l'on déplace et que l'on zoome, sans qu'elle gêne le défilement de l'accueil : au doigt, il en
 * faut deux ; à la souris, la molette zoome une fois la carte touchée, et jusqu'à ce qu'on en sorte.
 */
@Component({
  selector: 'kiwibi-map-widget',
  imports: [RouterLink, TranslatePipe],
  template: `
    <div class="kb-tile-map" role="group" [attr.aria-label]="'La carte de mes lieux. {{places}}' | translate: { places: spoken() }">
      <div #box class="kb-map" (pointerdown)="touched($event)" (mouseleave)="map?.scrollWheelZoom?.disable()"></div>
      <a class="btn btn-plain btn-sm" routerLink="/map"><i class="bi bi-arrows-fullscreen me-2" aria-hidden="true"></i>{{ 'Ouvrir en grand' | translate }}</a>
    </div>
  `,
})
export class MapWidget {
  private readonly base = inject(MapBase);
  private readonly park = inject(Park);
  private readonly router = inject(Router);
  private readonly destroyed = inject(DestroyRef);
  private readonly box = viewChild.required<ElementRef<HTMLElement>>('box');
  private readonly placed = computed(() => (this.park.places() ?? []).filter((p) => p.position).map((place) => ({ place, name: nameOf(place) })),
    // Relus à chaque mesure : la carte ne se redessine que si un lieu a changé.
    { equal: (a, b) => JSON.stringify(a) === JSON.stringify(b) });
  protected readonly spoken = computed(() => this.placed().map((one) => one.name).join(' ; '));

  protected map: L.Map | null = null;
  private readonly pins = L.layerGroup();
  /** Cadrée par nous, et non par la personne. */
  private fitting = false;
  /** La personne l'a déplacée : la vue est à elle jusqu'à ce qu'elle quitte l'accueil. */
  private moved = false;

  constructor() {
    let observer: ResizeObserver | undefined;
    effect(() => {
      if (!this.base.settings()) return;
      if (!this.map) {
        this.map = L.map(this.box().nativeElement, this.base.options({ dragging: false, scrollWheelZoom: false }));
        this.base.prepare(this.map, this.destroyed);
        this.map.attributionControl.setPrefix(false);
        this.map.on('movestart', () => (this.moved ||= !this.fitting));
        this.pins.addTo(this.map);
        observer = new ResizeObserver(() => this.show());
        observer.observe(this.box().nativeElement);
      }
      this.pins.clearLayers();
      for (const { place, name } of this.placed()) {
        const open = () => void this.router.navigate(['/map'], { queryParams: { place: place.id } });
        pin(place.position!, { category: 'other', icon: 'bi-house', color: 'humidity' }, name, place.offline > 0)
          .on('click', open).on('keydown', (e: L.LeafletKeyboardEvent) => {
            if (e.originalEvent.key === 'Enter') open();
          }).addTo(this.pins);
      }
      this.show();
    });
    this.destroyed.onDestroy(() => {
      observer?.disconnect();
      this.map?.remove();
    });
  }

  /** Un seul doigt est pour la page ; une souris déplace la carte, et sa molette la zoome. */
  protected touched({ pointerType }: PointerEvent): void {
    const handlers = this.map ? [this.map.dragging, this.map.scrollWheelZoom] : [];
    for (const one of handlers) {
      if (pointerType === 'mouse') one.enable();
      else one.disable();
    }
  }

  /** Tous les lieux dans le cadre, tant que la personne n'a pas choisi sa vue. */
  private show(): void {
    const points = this.placed().map(({ place }) => toLatLng(place.position!));
    this.fitting = true;
    this.map!.invalidateSize({ animate: false });
    if (points.length && !this.moved) this.map!.fitBounds(L.latLngBounds(points), { maxZoom: 14, padding: [30, 30], animate: false });
    this.fitting = false;
  }
}

const nameOf = (place: Place): string => (place.offline ? t('{{name}}, {{count}} hors ligne', { name: place.name, count: place.offline }) : place.name);
