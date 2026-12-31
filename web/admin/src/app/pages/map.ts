import { httpResource } from '@angular/common/http';
import {
  Component, DestroyRef, ElementRef, Injector, afterNextRender, computed, effect, inject, input, numberAttribute, signal, untracked, viewChild,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { LeafletDirective } from '@bluehalo/ngx-leaflet';
import { LeafletMarkerClusterDirective } from '@bluehalo/ngx-leaflet-markercluster';
import { errorMessage } from '@kiwibi/core/errors';
import { latest } from '@kiwibi/core/latest';
import { groupIcon, mapOptions, pin, prepareMap, toLatLng } from '@kiwibi/core/map';
import { Band } from '@kiwibi/shared/band';
import * as L from 'leaflet';
import { t } from '@kiwibi/core/translation';
import { TranslatePipe } from '@ngx-translate/core';
import { liveRequest } from '../core/live';
import { MapPlace, MapView } from '../core/models';

const placeKind = { category: 'place', icon: 'bi-house-door', color: 'other' };
const words = (_: number, suspended: number) =>
  ' ' + (suspended ? t('lieux, dont {{suspended}} de comptes suspendus', { suspended }) : t('lieux'));

/** Les lieux des clients, à leur position, regroupés quand ils sont proches. Jamais leur nom. */
@Component({
  imports: [Band, LeafletDirective, LeafletMarkerClusterDirective, RouterLink, TranslatePipe],
  template: `
    <kiwibi-band [heading]="'Carte des clients' | translate" [home]="'Administration' | translate" />
    <div class="kb-content">
      @if (problem(); as message) {
        <div class="kb-alert" role="alert">
          <i class="bi bi-exclamation-triangle" aria-hidden="true"></i><span class="flex-grow-1">{{ message }}</span>
          <button type="button" class="btn btn-plain" (click)="resource.reload()">{{ 'Réessayer' | translate }}</button>
        </div>
      }
      <section class="card" [attr.aria-label]="'Carte des lieux' | translate">
        @if (options(); as options) {
          <div
            class="kb-map" leaflet [leafletOptions]="options" [leafletMarkerCluster]="markers()"
            [leafletMarkerClusterOptions]="clusters" (leafletMapReady)="ready($event)"
          ></div>
          <p class="card-body small text-secondary mb-0">{{ counted() }}</p>
        } @else if (!problem()) {
          <p class="card-body text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
        }
      </section>
    </div>

    <!-- Le contenu de la bulle : Leaflet le déplace dans la carte, Angular continue de le tenir à jour. -->
    <div hidden>
      <div #card>
        @if (chosen(); as c) {
          <a class="kb-name text-break" [routerLink]="['/accounts', c.accountId]">{{ c.account }}</a>
          <div>
            @if (c.suspended) {
              <span class="kb-state off">{{ '@account-suspended' | translate }}</span>
            } @else {
              <span class="kb-state">{{ 'Actif' | translate }}</span>
            }
          </div>
          <div class="text-secondary">
            <i class="bi bi-geo-alt" aria-hidden="true"></i> @if (c.devices === 0) {
              {{ 'Lieu {{number}} · aucun appareil' | translate: { number: c.number } }}
            } @else if (c.devices === 1) {
              {{ 'Lieu {{number}} · 1 appareil' | translate: { number: c.number } }}
            } @else {
              {{ 'Lieu {{number}} · {{count}} appareils' | translate: { number: c.number, count: c.devices } }}
            }
          </div>
          <a class="btn btn-plain btn-sm mt-2" [routerLink]="['/accounts', c.accountId]">{{ 'Ouvrir le compte' | translate }}</a>
        } @else {
          {{ "Ce lieu n'est plus là." | translate }}
        }
      </div>
    </div>
  `,
})
export class MapPage {
  /** Dans l'adresse : un lieu à montrer, venu de la fiche d'un compte. */
  readonly account = input<string>();
  readonly place = input(undefined, { transform: (v: unknown) => (v === undefined ? undefined : numberAttribute(v)) });

  private readonly injector = inject(Injector);
  private readonly destroyed = inject(DestroyRef);

  protected readonly resource = httpResource<MapView>(liveRequest(() => '/api/map'));
  private readonly view = latest(this.resource);
  protected readonly problem = computed(() => { const error = this.resource.error(); return error ? errorMessage(error) : null; });

  /** Le fond ne change pas d'une lecture à l'autre : la carte n'est créée qu'une fois. */
  protected readonly options = computed(
    () => { const v = this.view(); return v && mapOptions(v); },
    { equal: (a, b) => !!a === !!b },
  );
  /** Seulement l'arrivée de la première lecture : une relecture en direct ne déplace pas la vue. */
  private readonly loaded = computed(() => !!this.view());
  private readonly places = computed(() => this.view()?.places ?? [],
    // Une relecture sans changement ne doit pas refermer les groupes ouverts.
    { equal: (a, b) => JSON.stringify(a) === JSON.stringify(b) });
  protected readonly counted = computed(() => {
    const [placed, total] = [this.places().length, this.view()?.total ?? 0];
    if (!total) return t("Aucun lieu pour l'instant.");
    return placed > 1
      ? t("{{placed}} lieux placés sur {{total}}. Un lieu sans position n'apparaît pas.", { placed, total })
      : t("{{placed}} lieu placé sur {{total}}. Un lieu sans position n'apparaît pas.", { placed, total });
  });
  protected readonly markers = computed(() =>
    this.places().map((p) => {
      const at = { latitude: p.latitude, longitude: p.longitude };
      const marker = pin(at, placeKind, p.suspended ? t('{{account}}, lieu {{number}}, suspendu', { account: p.account, number: p.number }) : t('{{account}}, lieu {{number}}', { account: p.account, number: p.number }), p.suspended);
      const open = () => this.open(p, marker.getLatLng());
      return marker.on('click', open).on('keydown', (e: L.LeafletKeyboardEvent) => {
        if (e.originalEvent.key === 'Enter') open();
      });
    }),
  );
  protected readonly clusters: L.MarkerClusterGroupOptions = {
    iconCreateFunction: groupIcon(words), showCoverageOnHover: false, maxClusterRadius: 50, spiderfyDistanceMultiplier: 1.6,
  };

  private readonly map = signal<L.Map | null>(null);
  private readonly card = viewChild.required<ElementRef<HTMLElement>>('card');
  private readonly popup = L.popup({ offset: [0, -14], minWidth: 220, maxWidth: 260 });
  private readonly chosenKey = signal<string | null>(null);
  protected readonly chosen = computed(() => this.places().find((p) => key(p) === this.chosenKey()));

  constructor() {
    // La vue se règle à l'ouverture et quand l'adresse change de lieu ; ensuite, elle appartient à la personne.
    effect(() => {
      const [map, account, number] = [this.map(), this.account(), this.place()];
      if (map && this.loaded()) untracked(() => this.look(map, account, number));
    });
  }

  protected ready(map: L.Map): void {
    prepareMap(map, this.destroyed);
    this.map.set(map);
  }

  private look(map: L.Map, account: string | undefined, number: number | undefined): void {
    map.invalidateSize();
    const places = this.places();
    const asked = places.find((p) => p.accountId === account && p.number === number);
    if (asked) {
      map.setView(toLatLng(asked), 17, { animate: false });
      this.open(asked, L.latLng(toLatLng(asked)));
      return;
    }
    const shown = account ? places.filter((p) => p.accountId === account) : places;
    if (shown.length) map.fitBounds(L.latLngBounds(shown.map((p) => toLatLng(p))), { padding: [40, 40], maxZoom: 14 });
  }

  private open(place: MapPlace, at: L.LatLng): void {
    this.chosenKey.set(key(place));
    // Après l'affichage du texte : la bulle se place selon sa hauteur.
    afterNextRender(() => {
      const map = this.map();
      if (map) this.popup.setLatLng(at).setContent(this.card().nativeElement).openOn(map);
    }, { injector: this.injector });
  }
}

const key = (p: MapPlace) => `${p.accountId}/${p.number}`;
