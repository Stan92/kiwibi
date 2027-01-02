import {
  Component, DestroyRef, ElementRef, Injector, afterNextRender, booleanAttribute, computed, effect, inject, input, signal, untracked, viewChild,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { LeafletDirective } from '@bluehalo/ngx-leaflet';
import { LeafletMarkerClusterDirective } from '@bluehalo/ngx-leaflet-markercluster';
import { TranslatePipe } from '@ngx-translate/core';
import * as L from 'leaflet';
import { Catalog } from '../core/catalog';
import { Clock } from '../core/clock';
import { ago } from '../core/format';
import { MapBase, clusterIcon, fullScreenChange, isFullScreen, pin, toLatLng } from '../core/map';
import { Device, Position } from '../core/models';
import { Park } from '../core/park';
import { t } from '../core/translation';

/** Les appareils sur une carte, regroupés quand ils sont proches, avec la bulle de celui que l'on touche. */
@Component({
  selector: 'kiwibi-device-map',
  imports: [LeafletDirective, LeafletMarkerClusterDirective, RouterLink, TranslatePipe],
  host: { style: 'display: contents' },
  template: `
    @if (options(); as options) {
      <div
        class="kb-map" leaflet [leafletOptions]="options" [leafletMarkerCluster]="markers()"
        [leafletMarkerClusterOptions]="clusters" (leafletMapReady)="ready($event)" (pointerdown)="touched($event)" (mouseleave)="left()"
      ></div>
    }
    <!-- Le contenu de la bulle : Leaflet le déplace dans la carte, Angular continue de le tenir à jour. -->
    <div hidden>
      <div #card>
        @if (chosen(); as c) {
          <a class="kb-name text-break" [routerLink]="['/devices', c.device.id]">{{ c.device.name }}</a>
          <div class="text-secondary"><i class="bi bi-geo-alt" aria-hidden="true"></i> {{ c.place }}</div>
          <div>
            <span class="kb-state" [class.off]="!c.device.online">@if (c.device.online) { {{ 'En ligne' | translate }} } @else { {{ 'Hors ligne' | translate }} }</span>
            <span class="text-secondary"> · {{ c.seen }}</span>
          </div>
          @for (m of c.measures; track m.metric) {
            <div><span class="text-secondary">{{ m.name }}</span> {{ m.text }}</div>
          }
        } @else {
          {{ "Cet appareil n'est plus là." | translate }}
        }
      </div>
    </div>
  `,
})
export class DeviceMap {
  private readonly base = inject(MapBase);
  private readonly catalog = inject(Catalog);
  private readonly clock = inject(Clock);
  private readonly injector = inject(Injector);
  private readonly destroyed = inject(DestroyRef);
  private readonly park = inject(Park);

  /** Null tant que rien n'est arrivé. */
  readonly devices = input.required<readonly Device[] | null>();
  /** Un lieu à montrer seul, ou un appareil sur lequel s'ouvrir. */
  readonly place = input<string>();
  readonly device = input<string>();
  /**
   * Posée au milieu d'une page qui défile, sans la retenir : au doigt, il en faut deux ; à la souris, la molette zoome une
   * fois la carte touchée, et jusqu'à ce qu'on en sorte. En plein écran, c'est une carte ordinaire.
   */
  readonly gentle = input(false, { transform: booleanAttribute });

  private readonly points = computed(
    () => (this.devices() ?? []).flatMap((d) => {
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
  protected readonly options = computed(() =>
    this.base.settings() && this.base.options(this.gentle() ? { dragging: false, scrollWheelZoom: false } : {}));
  private readonly map = signal<L.Map | null>(null);
  /** Cadrée par nous, et non par la personne. */
  private fitting = false;
  /** La personne l'a déplacée : la vue est à elle. */
  private moved = false;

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
    // La vue se règle à l'ouverture et quand on change de lieu ; ensuite, elle appartient à l'utilisateur.
    const ready = computed(() => !!this.devices() && !!this.park.places());
    effect(() => {
      const [map, place, id] = [this.map(), this.place(), this.device()];
      if (map && ready()) untracked(() => this.look(map, place, id));
    });
  }

  protected ready(map: L.Map): void {
    this.base.prepare(map, this.destroyed);
    if (this.gentle()) {
      map.attributionControl.setPrefix(false);
      map.on('movestart', () => (this.moved ||= !this.fitting));
      map.on(fullScreenChange, () => this.handle(isFullScreen(map)));
      // Son cadre change de taille avec l'accueil : tout y reste visible tant que la personne n'a pas choisi sa vue.
      map.on('resize', () => {
        if (!this.moved && this.devices() && this.park.places()) this.look(map, this.place(), undefined);
      });
    }
    this.map.set(map);
  }

  protected touched({ pointerType }: PointerEvent): void {
    const map = this.map();
    if (this.gentle() && map && !isFullScreen(map)) this.handle(pointerType === 'mouse');
  }

  protected left(): void {
    const map = this.map();
    if (this.gentle() && map && !isFullScreen(map)) map.scrollWheelZoom.disable();
  }

  /** Déplacer et zoomer d'un seul doigt, ou à la molette. */
  private handle(on: boolean): void {
    for (const one of [this.map()!.dragging, this.map()!.scrollWheelZoom]) {
      if (on) one.enable();
      else one.disable();
    }
  }

  private look(map: L.Map, place: string | undefined, id: string | undefined): void {
    this.fitting = true;
    map.invalidateSize({ animate: false });
    const device = this.devices()!.find((d) => d.id === id);
    const at = device && this.park.positionOf(device);
    if (at) {
      map.setView(toLatLng(at), 17, { animate: false });
      this.open(device.id, L.latLng(toLatLng(at)));
    } else {
      const places = this.park.places()!.filter((p) => !place || p.id === place).map((p) => p.position);
      const inPlace = this.devices()!.filter((d) => !place || d.placeId === place).map((d) => this.park.positionOf(d));
      const positions = [...inPlace, ...places].filter((p): p is Position => !!p);
      if (positions.length) map.fitBounds(L.latLngBounds(positions.map(toLatLng)), { padding: this.gentle() ? [30, 30] : [40, 40], maxZoom: 16, animate: !this.gentle() });
    }
    this.fitting = false;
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
