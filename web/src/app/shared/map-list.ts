import { CdkVirtualScrollViewport, ScrollingModule } from '@angular/cdk/scrolling';
import { Component, DestroyRef, ElementRef, afterNextRender, computed, effect, inject, input, output, signal, viewChild } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { Catalog } from '../core/catalog';
import { Clock } from '../core/clock';
import { ago } from '../core/format';
import { DeviceKind, MapDevice } from '../core/models';
import { Park } from '../core/park';
import { Rooms } from '../core/rooms';
import { Session } from '../core/session';
import { t } from '../core/translation';
import { fold } from './search/search';

/** Un appareil, ou un objet derrière lui : il se montre à la place de sa carte. */
interface Line {
  key: string;
  device: MapDevice;
  name: string;
  kind: DeviceKind;
  roomId: string | null;
  /** La carte qui porte cet objet. */
  holder: string | null;
  placed: boolean;
  place: string;
  text: string;
}
type Row = Line | { key: string; heading: string };

/** Hauteur d'une ligne, en pixels : la même dans _components.scss. */
const rowHeight = 56;

/**
 * Chercher un appareil, et le voir sur la carte. Seules les lignes visibles existent dans la page : des milliers
 * d'appareils ne la ralentissent pas.
 */
@Component({
  selector: 'kiwibi-map-list',
  imports: [ScrollingModule, TranslatePipe],
  host: { class: 'kb-map-list', role: 'region', '[attr.aria-label]': 'label()' },
  template: `
    <header>
      <label class="find">
        <i class="bi bi-search" aria-hidden="true"></i>
        <input
          #find type="search" [value]="query()" [placeholder]="'Nom, lieu ou pièce' | translate"
          [attr.aria-label]="'Chercher un appareil' | translate" (input)="search(find.value)"
        />
      </label>
      <button type="button" class="btn btn-plain" [attr.aria-label]="'Replier la liste' | translate" [title]="'Replier la liste' | translate" (click)="hide.emit()">
        <i class="bi bi-chevron-right" aria-hidden="true"></i>
      </button>
    </header>
    <span class="visually-hidden" role="status">@if (query().trim()) { {{ found().length === 1 ? ('1 résultat' | translate) : ('{{count}} résultats' | translate: { count: found().length }) }} }</span>
    @if (rows().length) {
      <cdk-virtual-scroll-viewport
        [itemSize]="height" [minBufferPx]="300" [maxBufferPx]="600" (pointerleave)="look.emit(null)"
      >
        <ng-container *cdkVirtualFor="let row of rows(); trackBy: byKey; let index = index">
          @if ('heading' in row) {
            <h3>{{ row.heading }}</h3>
          } @else {
            <button
              type="button" class="row-item" [class.on]="row.key === current()" [class.none]="!row.placed" [attr.data-index]="index"
              (pointerenter)="enter($event, row)" (focus)="focused($event, row)" (click)="choose(row)"
              (keydown.arrowdown)="step($event, index, 1)" (keydown.arrowup)="step($event, index, -1)"
            >
              <span class="kb-kind {{ row.kind.color }}"><i class="bi {{ row.kind.icon }}" aria-hidden="true"></i></span>
              <span class="what">
                <b>@for (part of marked(row.name); track $index) { @if (part.hit) {<mark>{{ part.text }}</mark>} @else {{{ part.text }}} }</b>
                <small [class.off]="!row.device.online">{{ detail(row) }}</small>
              </span>
              @if (!row.placed && session.canManage()) { <span class="place">{{ 'Placer' | translate }}</span> }
            </button>
          }
        </ng-container>
      </cdk-virtual-scroll-viewport>
    } @else if (query().trim()) {
      <p class="empty">{{ 'Aucun appareil ne porte ce nom.' | translate }}</p>
    } @else {
      <p class="empty">{{ 'Aucun appareil ici.' | translate }}</p>
    }
  `,
})
export class MapList {
  private readonly catalog = inject(Catalog);
  private readonly clock = inject(Clock);
  private readonly park = inject(Park);
  private readonly rooms = inject(Rooms);
  protected readonly session = inject(Session);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  readonly devices = input.required<readonly MapDevice[]>();
  /** Désigné sur la carte ; null : plus aucun. */
  readonly look = output<string | null>();
  /** Choisi : la carte s'en approche. */
  readonly go = output<string>();
  /** Sans position : à lui en donner une. */
  readonly place = output<string>();
  /** Ceux que la recherche a trouvés ; null : rien n'est cherché. */
  readonly hits = output<ReadonlySet<string> | null>();
  /** Ceux dont la ligne est à l'écran. */
  readonly visible = output<ReadonlySet<string>>();
  readonly hide = output();

  protected readonly label = computed(() => t('Liste des appareils'));
  protected readonly height = rowHeight;
  protected readonly query = signal('');
  protected readonly current = signal<string | null>(null);
  private readonly viewport = viewChild(CdkVirtualScrollViewport);
  private readonly words = computed(() => fold(this.query()).split(/\s+/).filter(Boolean));

  private readonly lines = computed<Line[]>(() => {
    const order = new Intl.Collator(undefined, { numeric: true, sensitivity: 'base' });
    return this.devices().flatMap((device) => {
      const place = this.park.placeName(device.placeId);
      const placed = !!this.park.positionOf(device);
      const line = (key: string, name: string, kind: DeviceKind, roomId: string | null, holder: string | null): Line =>
        ({ key, device, name, kind, roomId, holder, placed, place, text: fold(`${name} ${place} ${this.rooms.find(roomId)?.name ?? ''}`) });
      return [
        line(device.id, device.name, device.kind, device.roomId, null),
        ...device.objects.map((o) => line(`${device.id}/${o.id}`, o.name, o.kind, o.roomId, device.name)),
      ];
    }).sort((a, b) => +b.placed - +a.placed || (a.placed ? order.compare(a.place, b.place) : 0) || order.compare(a.name, b.name));
  });
  protected readonly found = computed(() => {
    const words = this.words();
    return words.length ? this.lines().filter((l) => words.every((w) => l.text.includes(w))) : this.lines();
  });
  protected readonly rows = computed<Row[]>(() => {
    const rows: Row[] = [];
    let last: string | undefined;
    for (const line of this.found()) {
      const heading = line.placed ? line.place : t('Sans position');
      const key = line.placed ? `#${line.device.placeId}` : '#';
      if (key !== last) rows.push({ key: (last = key), heading });
      rows.push(line);
    }
    return rows;
  });

  constructor() {
    // Les lignes à l'écran changent en faisant défiler, et quand la liste change.
    effect((stop) => {
      const moves = this.viewport()?.renderedRangeStream.subscribe(() => this.seen());
      stop(() => moves?.unsubscribe());
    });
    effect(() => {
      this.rows();
      setTimeout(() => this.seen());
    });
    // Le plein écran et la feuille d'un téléphone changent sa hauteur sans changer celle de la fenêtre.
    const observer = new ResizeObserver(() => this.viewport()?.checkViewportSize());
    afterNextRender(() => observer.observe(this.host.nativeElement));
    inject(DestroyRef).onDestroy(() => observer.disconnect());
  }

  protected readonly byKey = (_: number, row: Row): string => row.key;

  protected search(text: string): void {
    this.query.set(text);
    this.current.set(null);
    this.look.emit(null);
    this.viewport()?.scrollToIndex(0);
    this.hits.emit(this.words().length ? new Set(this.found().map((l) => l.device.id)) : null);
  }

  /** La souris seulement : au doigt, toucher suffit. */
  protected enter(event: PointerEvent, line: Line): void {
    if (event.pointerType === 'mouse') this.show(line);
  }

  protected focused(event: FocusEvent, line: Line): void {
    if ((event.target as HTMLElement).matches(':focus-visible')) this.show(line);
  }

  private show(line: Line): void {
    this.current.set(line.key);
    this.look.emit(line.placed ? line.device.id : null);
  }

  protected choose(line: Line): void {
    this.current.set(line.key);
    if (line.placed) this.go.emit(line.device.id);
    else if (this.session.canManage()) this.place.emit(line.device.id);
  }

  /** Flèches haut et bas : la ligne voisine, en sautant les titres, même si elle n'est pas encore dessinée. */
  protected step(event: Event, from: number, by: 1 | -1): void {
    event.preventDefault();
    const rows = this.rows();
    let to = from + by;
    while (rows[to] && 'heading' in rows[to]) to += by;
    if (!rows[to]) return;
    const view = this.viewport()!;
    const [top, room] = [view.measureScrollOffset(), view.getViewportSize()];
    if (to * rowHeight < top) view.scrollToOffset(to * rowHeight);
    else if ((to + 1) * rowHeight > top + room) view.scrollToOffset((to + 1) * rowHeight - room);
    const focus = (left: number) => {
      const line = this.host.nativeElement.querySelector<HTMLElement>(`[data-index="${to}"]`);
      if (line) line.focus({ preventScroll: true });
      else if (left) requestAnimationFrame(() => focus(left - 1));
    };
    focus(5);
  }

  private seen(): void {
    const range = this.viewport()?.getRenderedRange();
    if (range) this.visible.emit(new Set(this.rows().slice(range.start, range.end).flatMap((r) => ('heading' in r ? [] : [r.device.id]))));
  }

  protected detail({ device, roomId, holder }: Line): string {
    const room = this.rooms.find(roomId)?.name ?? t('Sans affectation');
    if (!device.online) return `${room} · ${t('Hors ligne')} · ${device.lastSeenAt ? ago(device.lastSeenAt, this.clock.now()) : t('jamais vu')}`;
    if (holder) return `${room} · ${t('sur {{name}}', { name: holder })}`;
    return `${room} · ${device.value ? this.catalog.of(device.id).measure(device.value) : t('En ligne')}`;
  }

  /** Le nom, avec ce qui a été cherché. */
  protected marked(name: string): { text: string; hit: boolean }[] {
    const plain = fold(name);
    // Une lettre qui change de longueur sans ses accents décalerait tout.
    const word = plain.length === name.length ? this.words().find((w) => plain.includes(w)) : undefined;
    if (!word) return [{ text: name, hit: false }];
    const at = plain.indexOf(word);
    return [
      { text: name.slice(0, at), hit: false }, { text: name.slice(at, at + word.length), hit: true }, { text: name.slice(at + word.length), hit: false },
    ].filter((p) => p.text);
  }
}
