import { httpResource } from '@angular/common/http';
import {
  Component, DestroyRef, ElementRef, Injector, afterNextRender, computed, effect, inject, input, signal, untracked, viewChild,
} from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { LeafletDirective } from '@bluehalo/ngx-leaflet';
import { LeafletMarkerClusterDirective } from '@bluehalo/ngx-leaflet-markercluster';
import * as L from 'leaflet';
import { Clock } from '../../core/clock';
import { Catalog } from '../../core/catalog';
import { ago } from '../../core/format';
import { latest } from '../../core/latest';
import { MapBase, clusterIcon, pin, toLatLng } from '../../core/map';
import { Device, Position } from '../../core/models';
import { Park } from '../../core/park';
import { refreshOnChange } from '../../core/refresh';
import { Session } from '../../core/session';
import { t } from '../../core/translation';
import { TranslatePipe } from '@ngx-translate/core';
import { Band } from '../../shared/band';
import { PlaceViews } from '../places/place-views';

/** Les appareils sur une carte OpenStreetMap, regroupés quand ils sont proches. */
@Component({
  imports: [Band, PlaceViews, LeafletDirective, LeafletMarkerClusterDirective, RouterLink, TranslatePipe],
  templateUrl: './map.html',
})
export class MapPage {
  /** Dans l'adresse : un lieu à montrer seul, ou un appareil sur lequel s'ouvrir. */
  readonly place = input<string>();
  readonly device = input<string>();

  private readonly base = inject(MapBase);
  private readonly clock = inject(Clock);
  private readonly router = inject(Router);
  private readonly injector = inject(Injector);
  private readonly destroyed = inject(DestroyRef);
  private readonly catalog = inject(Catalog);
  protected readonly park = inject(Park);
  protected readonly session = inject(Session);

  private readonly resource = httpResource<Device[]>(() => (this.session.profile() ? { url: '/api/map/devices' } : undefined));
  private readonly devices = latest(this.resource, this.session.profile);
  protected readonly failed = computed(() => !!this.resource.error() || this.base.failed() || this.park.failed());

  protected readonly state = signal<'all' | 'online' | 'offline'>('all');
  private readonly inPlace = computed(() => (this.devices() ?? []).filter((d) => !this.place() || d.placeId === this.place()));
  protected readonly states = computed(() => {
    const online = this.inPlace().filter((d) => d.online).length;
    return [
      { value: 'all' as const, name: t('Tous'), count: this.inPlace().length },
      { value: 'online' as const, name: t('En ligne'), count: online },
      { value: 'offline' as const, name: t('Hors ligne'), count: this.inPlace().length - online },
    ];
  });
  private readonly shown = computed(() =>
    this.inPlace().filter((d) => this.state() === 'all' || d.online === (this.state() === 'online')),
  );
  protected readonly unplaced = computed(() => this.shown().filter((d) => !this.park.positionOf(d)).length);

  private readonly points = computed(
    () => this.shown().flatMap((d) => {
      const position = this.park.positionOf(d);
      return position ? [{ id: d.id, name: d.name, kind: d.kind, online: d.online, position }] : [];
    }),
    // Une nouvelle mesure ne change aucun point : sans cette comparaison, elle refermerait les groupes ouverts.
    { equal: (a, b) => JSON.stringify(a) === JSON.stringify(b) },
  );
  protected readonly markers = computed(() =>
    this.points().map((p) => {
      const marker = pin(p.position, p.kind, p.online ? t('{{name}}, en ligne', { name: p.name }) : t('{{name}}, hors ligne', { name: p.name }), !p.online);
      const open = () => this.open(p.id, marker.getLatLng());
      return marker.on('click', open).on('keydown', (e: L.LeafletKeyboardEvent) => {
        if (e.originalEvent.key === 'Enter') open();
      });
    }),
  );
  protected readonly clusters: L.MarkerClusterGroupOptions = {
    iconCreateFunction: clusterIcon, showCoverageOnHover: false, maxClusterRadius: 50, spiderfyDistanceMultiplier: 1.6,
  };

  protected readonly options = computed(() => this.base.settings() && this.base.options());
  private readonly map = signal<L.Map | null>(null);

  // La bulle d'un appareil.
  private readonly card = viewChild.required<ElementRef<HTMLElement>>('card');
  private readonly popup = L.popup({ offset: [0, -14], minWidth: 220, maxWidth: 220 });
  private readonly chosenId = signal<string | null>(null);
  protected readonly chosen = computed(() => {
    const device = this.devices()?.find((d) => d.id === this.chosenId());
    return device && {
      device, place: this.park.placeName(device.placeId),
      seen: device.lastSeenAt ? t('vu {{ago}}', { ago: ago(device.lastSeenAt, this.clock.now()) }) : t('jamais vu'),
      measures: device.latest.map((l) => ({ metric: l.metric, name: this.catalog.of(device.id).name(l.metric), text: this.catalog.of(device.id).measure(l) })),
    };
  });

  constructor() {
    refreshOnChange(() => this.resource.reload());

    // La vue se règle à l'ouverture et quand on change de lieu ; ensuite, elle appartient à l'utilisateur.
    const ready = computed(() => !!this.devices() && !!this.park.places());
    effect(() => {
      const [map, place, id] = [this.map(), this.place(), this.device()];
      if (map && ready()) untracked(() => this.look(map, place, id));
    });
  }

  protected ready(map: L.Map): void {
    this.base.prepare(map, this.destroyed);
    this.map.set(map);
  }

  protected reload(): void {
    this.base.reload();
    this.park.reload();
    this.resource.reload();
  }

  protected choosePlace(place: string): void {
    void this.router.navigate([], { queryParams: { place: place || null }, replaceUrl: true });
  }

  private look(map: L.Map, place: string | undefined, id: string | undefined): void {
    map.invalidateSize();
    const device = this.devices()!.find((d) => d.id === id);
    const at = device && this.park.positionOf(device);
    if (at) {
      map.setView(toLatLng(at), 17, { animate: false });
      this.open(device.id, L.latLng(toLatLng(at)));
      return;
    }
    const places = this.park.places()!.filter((p) => !place || p.id === place).map((p) => p.position);
    const positions = [...this.inPlace().map((d) => this.park.positionOf(d)), ...places].filter((p): p is Position => !!p);
    if (positions.length) map.fitBounds(L.latLngBounds(positions.map(toLatLng)), { padding: [40, 40], maxZoom: 16 });
  }

  private open(id: string, at: L.LatLng): void {
    this.chosenId.set(id);
    // Après l'affichage du texte : la bulle se place selon sa hauteur.
    afterNextRender(() => {
      const map = this.map();
      if (map) this.popup.setLatLng(at).setContent(this.card().nativeElement).openOn(map);
    }, { injector: this.injector });
  }
}
