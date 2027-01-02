import { httpResource } from '@angular/common/http';
import {
  Component, DestroyRef, ElementRef, Injector, afterNextRender, booleanAttribute, computed, effect, inject, input, output, signal, untracked, viewChild,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { LeafletDirective } from '@bluehalo/ngx-leaflet';
import { TranslatePipe } from '@ngx-translate/core';
import * as L from 'leaflet';
import { Catalog } from '../core/catalog';
import { Clock } from '../core/clock';
import { ago } from '../core/format';
import { latest } from '../core/latest';
import { MapBase, clusterIcon, fullScreenChange, isFullScreen, leaveFullScreen, pin, toLatLng } from '../core/map';
import { MapDevices } from '../core/map-devices';
import { Device, MapDevice, Position } from '../core/models';
import { Park } from '../core/park';
import { refreshOnChange, reloader } from '../core/refresh';
import { t } from '../core/translation';
import { MapList } from './map-list';

/** Un point déjà posé, et de quoi savoir ce qui a changé. */
interface Point {
  marker: L.Marker;
  at: string;
  look: string;
}

/** Les appareils sur une carte, regroupés quand ils sont proches, avec la bulle de celui que l'on touche. */
@Component({
  selector: 'kiwibi-device-map',
  imports: [LeafletDirective, MapList, RouterLink, TranslatePipe],
  host: { style: 'display: contents' },
  template: `
    @if (options(); as options) {
      <div [class.kb-map-frame]="list()" [class.listed]="opened()" [style.display]="list() ? null : 'contents'">
        <div
          class="kb-map" [class.searching]="hits()" leaflet [leafletOptions]="options"
          (leafletMapReady)="ready($event)" (pointerdown)="touched($event)" (mouseleave)="left()"
        ></div>
        @if (list()) {
          @if (opened()) {
            <kiwibi-map-list
              [devices]="devices() ?? []" (look)="show($event)" (go)="go($event)" (hits)="hits.set($event)"
              (visible)="rows.set($event)" (hide)="hide()" (place)="toPlace($event)"
            />
          } @else {
            <button type="button" class="kb-map-open" [title]="'Chercher un appareil' | translate" (click)="opened.set(true)">
              <i class="bi bi-search" aria-hidden="true"></i> <span>{{ 'Chercher un appareil' | translate }}</span>
            </button>
          }
        }
      </div>
    }
    <!-- Le contenu de la bulle : Leaflet le déplace dans la carte, Angular continue de le tenir à jour. -->
    <div hidden>
      <div #card>
        @if (chosen(); as c) {
          <a class="kb-name text-break" [routerLink]="['/devices', c.device.id]">{{ c.device.name }}</a>
          <div class="text-secondary"><i class="bi bi-geo-alt" aria-hidden="true"></i> {{ c.place }}</div>
          <div>
            <span class="kb-state" [class.off]="!c.device.online">@if (c.device.online) { {{ 'En ligne' | translate }} } @else { {{ 'Hors ligne' | translate }} }</span>
            @if (c.seen) { <span class="text-secondary"> · {{ c.seen }}</span> }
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
  private readonly source = inject(MapDevices);

  /** Null tant que rien n'est arrivé. */
  readonly devices = input.required<readonly MapDevice[] | null>();
  /** Un lieu à montrer seul, ou un appareil sur lequel s'ouvrir. */
  readonly place = input<string>();
  readonly device = input<string>();
  /**
   * Posée au milieu d'une page qui défile, sans la retenir : au doigt, il en faut deux ; à la souris, la molette zoome une
   * fois la carte touchée, et jusqu'à ce qu'on en sorte. En plein écran, c'est une carte ordinaire.
   */
  readonly gentle = input(false, { transform: booleanAttribute });
  /** Avec la liste des appareils à côté, pour en chercher un. */
  readonly list = input(false, { transform: booleanAttribute });
  /** Un appareil sans position, à placer. */
  readonly placing = output<string>();

  protected readonly options = computed(() =>
    this.base.settings() && this.base.options(this.gentle() ? { dragging: false, scrollWheelZoom: false } : {}));
  private readonly map = signal<L.Map | null>(null);
  /** Cadrée par nous, et non par la personne. */
  private fitting = false;
  /** La personne l'a déplacée : la vue est à elle. */
  private moved = false;

  // Les points. Seul ce qui change est refait : un groupe ouvert le reste quand un autre appareil passe hors ligne.
  protected readonly points = new Map<string, Point>();
  private readonly group = L.markerClusterGroup({
    iconCreateFunction: (cluster) => {
      const icon = clusterIcon(cluster);
      const hits = untracked(this.hits);
      if (hits && cluster.getAllChildMarkers().some((m) => hits.has(this.idOf(m)))) icon.options.className += ' hit';
      return icon;
    },
    showCoverageOnHover: false, maxClusterRadius: 50, spiderfyDistanceMultiplier: 1.6,
  });
  private readonly ids = new WeakMap<L.Layer, string>();

  // La liste. Ouverte d'office là où elle a la place.
  protected readonly opened = signal(matchMedia('(min-width: 768px)').matches);
  /** Ceux que la recherche a trouvés ; les autres s'estompent. */
  protected readonly hits = signal<ReadonlySet<string> | null>(null);
  protected readonly rows = signal<ReadonlySet<string>>(new Set());
  /** L'appareil désigné dans la liste, et l'anneau qui le montre. */
  private here: string | null = null;
  private glide: ReturnType<typeof setTimeout> | undefined;
  private readonly ring = L.marker([0, 0], {
    icon: L.divIcon({ className: 'kb-map-ring', iconSize: [58, 58] }), interactive: false, keyboard: false, zIndexOffset: 1000,
  }).bindTooltip('', { permanent: true, direction: 'top', offset: [0, -26], className: 'kb-map-name' });

  // La bulle d'un appareil.
  private readonly card = viewChild.required<ElementRef<HTMLElement>>('card');
  private readonly popup = L.popup({ offset: [0, -14], minWidth: 220, maxWidth: 220, autoPanPaddingTopLeft: [52, 12] });
  private readonly chosenId = signal<string | null>(null);
  private readonly detail = httpResource<Device>(() => (this.chosenId() ? `/api/devices/${encodeURIComponent(this.chosenId()!)}` : undefined));
  private readonly details = latest(this.detail, this.chosenId);
  protected readonly chosen = computed(() => {
    const device = this.devices()?.find((d) => d.id === this.chosenId());
    if (!device) return null;
    const full = this.details();
    const seen = full ? full.lastSeenAt : device.lastSeenAt;
    const words = this.catalog.of(device.id);
    return {
      device, place: this.park.placeName(device.placeId),
      seen: seen ? t('vu {{ago}}', { ago: ago(seen, this.clock.now()) }) : full || !device.online ? t('jamais vu') : '',
      measures: (full?.latest ?? []).map((l) => ({ metric: l.metric, name: words.name(l.metric), text: words.measure(l) })),
    };
  });

  constructor() {
    refreshOnChange(reloader(this.detail));
    effect(() => {
      const [map, devices] = [this.map(), this.devices()];
      const places = this.park.places();
      if (map && devices && places) this.draw(devices);
    });
    // La vue se règle à l'ouverture et quand on change de lieu ; ensuite, elle appartient à l'utilisateur.
    const ready = computed(() => !!this.devices() && !!this.park.places());
    effect(() => {
      const [map, place, id] = [this.map(), this.place(), this.device()];
      if (map && ready()) untracked(() => this.look(map, place, id));
    });
    effect(() => {
      this.hits();
      if (!this.map()) return;
      for (const { marker } of this.points.values()) this.mark(marker);
      this.group.refreshClusters();
    });
    effect(() => this.source.watch(this.list() && this.opened() ? this.rows() : new Set()));
    // Les mesures arrivent après le nom : la bulle reprend la bonne hauteur.
    effect(() => {
      if (this.chosen()?.measures.length) afterNextRender(() => this.popup.isOpen() && this.popup.update(), { injector: this.injector });
    });
    this.destroyed.onDestroy(() => clearTimeout(this.glide));
  }

  protected ready(map: L.Map): void {
    this.base.prepare(map, this.destroyed);
    map.addLayer(this.group);
    map.on('moveend', () => this.point());
    this.group.on('animationend spiderfied unspiderfied', () => this.point());
    // Son cadre change de taille, avec l'accueil ou la liste : tout y reste visible tant que la personne n'a pas choisi sa vue.
    map.on('movestart', () => (this.moved ||= !this.fitting));
    map.on('resize', () => {
      if (!this.moved && !this.fitting && this.devices() && this.park.places()) this.look(map, this.place(), undefined);
    });
    if (this.gentle()) {
      map.attributionControl.setPrefix(false);
      map.on(fullScreenChange, () => this.handle(isFullScreen(map)));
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

  private idOf(marker: L.Layer): string {
    return this.ids.get(marker) ?? '';
  }

  private draw(devices: readonly MapDevice[]): void {
    const gone = new Map(this.points);
    const [add, remove, again]: L.Marker[][] = [[], [], []];
    for (const d of devices) {
      const position = this.park.positionOf(d);
      if (!position) continue;
      const name = d.online ? t('{{name}}, en ligne', { name: d.name }) : t('{{name}}, hors ligne', { name: d.name });
      const [at, look] = [`${position.latitude} ${position.longitude}`, `${name} ${d.kind.icon} ${d.kind.color} ${d.online}`];
      const known = this.points.get(d.id);
      if (known?.at === at) {
        gone.delete(d.id);
        if (known.look === look) continue;
        known.look = look;
        const fresh = pin(position, d.kind, name, !d.online).options;
        Object.assign(known.marker.options, { title: fresh.title, offline: !d.online });
        known.marker.setIcon(fresh.icon!);
        this.mark(known.marker);
        again.push(known.marker);
      } else {
        const marker = this.pin(d, position, name);
        add.push(marker);
        if (known) remove.push(known.marker);
        gone.delete(d.id);
        this.points.set(d.id, { marker, at, look });
      }
    }
    for (const [id, { marker }] of gone) {
      remove.push(marker);
      this.points.delete(id);
    }
    if (remove.length) this.group.removeLayers(remove);
    if (add.length) this.group.addLayers(add);
    if (again.length) this.group.refreshClusters(again);
    if (add.length || remove.length) this.point();
  }

  private pin(d: MapDevice, position: Position, name: string): L.Marker {
    const marker = pin(position, d.kind, name, !d.online);
    this.ids.set(marker, d.id);
    const open = () => this.open(d.id, marker.getLatLng());
    return marker.on('click', open).on('add', () => this.mark(marker)).on('keydown', (e: L.LeafletKeyboardEvent) => {
      if (e.originalEvent.key === 'Enter') open();
    });
  }

  /** Trouvé par la recherche, ou estompé. */
  private mark(marker: L.Marker): void {
    marker.getElement()?.classList.toggle('hit', !!untracked(this.hits)?.has(this.idOf(marker)));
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
      if (positions.length) map.fitBounds(L.latLngBounds(positions.map(toLatLng)), { padding: this.gentle() ? [30, 30] : [40, 40], maxZoom: 16, animate: false });
    }
    this.fitting = false;
    this.moved = !!at;
  }

  // ——— Depuis la liste ———

  /** Désigne un appareil. Déjà visible : la carte ne bouge pas. Sinon elle glisse jusqu'à lui, un instant après : la souris ne fait peut-être que passer. */
  protected show(id: string | null): void {
    clearTimeout(this.glide);
    this.here = id;
    this.point();
    const [map, at] = [this.map(), id && this.points.get(id)?.marker.getLatLng()];
    if (!map || !at || map.getBounds().pad(-0.04).contains(at)) return;
    this.glide = setTimeout(() => map.panTo(at, { animate: !matchMedia('(prefers-reduced-motion: reduce)').matches }), 250);
  }

  /** L'anneau et le nom, sur l'appareil ou sur le groupe qui le contient. */
  private point(): void {
    const map = this.map();
    const device = this.here && this.devices()?.find((d) => d.id === this.here);
    const marker = device && this.points.get(device.id)?.marker;
    const seen = map && marker && this.group.getVisibleParent(marker);
    if (!seen) {
      this.ring.remove();
      return;
    }
    const name = document.createElement('span');
    name.textContent = device.name;
    this.ring.setLatLng(seen.getLatLng()).setTooltipContent(name).addTo(map);
  }

  /** S'approche d'un appareil, ouvre le groupe qui le cache, et montre sa bulle. */
  protected go(id: string): void {
    clearTimeout(this.glide);
    const [map, marker] = [this.map(), this.points.get(id)?.marker];
    if (!map || !marker) return;
    // La bulle le désigne : l'anneau et le nom feraient double emploi.
    this.show(null);
    map.closePopup();
    map.setView(marker.getLatLng(), Math.max(map.getZoom(), 16), { animate: false });
    this.group.zoomToShowLayer(marker, () => this.open(id, marker.getLatLng()));
  }

  protected hide(): void {
    this.opened.set(false);
    this.hits.set(null);
    this.show(null);
  }

  protected toPlace(id: string): void {
    leaveFullScreen(this.map()!);
    this.placing.emit(id);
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
