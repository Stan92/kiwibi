import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { Catalog, Order, Values } from '../../core/catalog';
import { Clock } from '../../core/clock';
import { bulbOf, elementKey, iconOf, isLight } from '../../core/elements';
import { ago } from '../../core/format';
import { Reading, RoomCard, ThingInRoom } from '../../core/home';
import { localPages } from '../../core/local-pages';
import { Park } from '../../core/park';
import { QuickOrders } from '../../core/quick-orders';
import { Rooms, iconOfRoom } from '../../core/rooms';
import { Session } from '../../core/session';
import { t } from '../../core/translation';
import { Pager } from '../../shared/pager';

/** Une mesure plus ancienne ne dit rien du présent : son âge est écrit à côté. */
const fresh = 3_600_000;
/** Les mesures qu'un picto suffit à reconnaître ; les autres se disent en toutes lettres. */
const icons: Record<string, string> = { temperature: 'bi-thermometer-half', humidity: 'bi-droplet' };
const later = 'kiwibi.arrange-later';

/** Ce que l'on vient de choisir, montré d'avance ; effacé dès que la carte annonce un changement, ou refuse. */
interface Ahead {
  /** L'état annoncé au moment du choix. */
  base: boolean | null;
  on: boolean;
  /** Pas encore confirmé par la carte. */
  waiting: boolean;
}

/** « Mes pièces » : la température, et ce qui s'allume, commandé sur place. Toucher le titre ouvre les appareils de la pièce. */
@Component({
  selector: 'kiwibi-room-cards',
  imports: [Pager, RouterLink, TranslatePipe],
  providers: [QuickOrders],
  template: `
    <section aria-labelledby="rooms-title">
      <div class="d-flex align-items-center justify-content-between mb-2">
        <h2 class="h3 mb-0" id="rooms-title">{{ arranged() ? ('Mes pièces' | translate) : ('Mes lieux' | translate) }}</h2>
        @if (arranged() && session.canManage()) {
          <a class="btn btn-link btn-sm" routerLink="/devices" [queryParams]="{ tab: 'rooms' }"><i class="bi bi-house-gear me-1" aria-hidden="true"></i>{{ 'Ranger' | translate }}</a>
        }
      </div>
      @if (inviting()) {
        <div class="kb-arrange">
          <i class="bi bi-house-gear" aria-hidden="true"></i>
          <span>{{ 'Rangez vos appareils par pièce : cette page vous les montrera pièce par pièce.' | translate }}</span>
          <div class="d-flex gap-2">
            <a class="btn btn-plain btn-sm" routerLink="/devices" [queryParams]="{ tab: 'rooms' }">{{ 'Ranger' | translate }}</a>
            <button type="button" class="btn btn-link btn-sm" (click)="notNow()">{{ 'Plus tard' | translate }}</button>
          </div>
        </div>
      }
      @for (group of groups(); track group.place) {
        @if (group.name) { <h3 class="h5 mt-3 mb-2">{{ group.name }}</h3> }
        <div class="kb-rooms">
          @for (card of group.cards; track card.key) {
            <section class="card kb-room" [attr.aria-label]="card.name">
              <a class="kb-room-head" [routerLink]="'/devices'" [queryParams]="card.params">
                <i class="bi" [class]="card.icon" aria-hidden="true"></i>
                <span class="kb-shrink flex-grow-1">
                  <strong class="text-break">{{ card.name }}</strong>
                  @if (card.readings.length) {
                    <span class="kb-room-readings">
                      @for (reading of card.readings; track reading.metric) {
                        <span [title]="reading.name">@if (reading.icon) { <i class="bi" [class]="reading.icon" aria-hidden="true"></i><span class="visually-hidden">{{ reading.name }}&ngsp;</span> } @else { {{ reading.name }} } <b>{{ reading.text }}</b>@if (reading.age && !card.age) {&ngsp;{{ reading.age }}}</span>
                      }
                      @if (card.age) { <span>&ngsp;{{ card.age }}</span> }
                    </span>
                  }
                </span>
                <i class="bi bi-chevron-right" aria-hidden="true"></i>
              </a>
              @for (thing of card.things; track thing.key) {
                <div class="kb-room-thing" [class.off]="!thing.reachable">
                  <span
                    class="kb-bulb" [class.lit]="thing.color" [class.on-dark]="thing.color && !isLight(thing.color)"
                    [style.background-color]="thing.color ? '#' + thing.color : null" aria-hidden="true"
                  ><i class="bi" [class]="thing.icon"></i></span>
                  <div class="kb-shrink flex-grow-1">
                    <a class="kb-name text-break" [routerLink]="['/devices', thing.one.deviceId]" [queryParams]="thing.one.element || thing.one.switches ? { tab: 'orders' } : null">{{ thing.one.name }}</a>
                    <div class="small text-secondary">
                      {{ thing.text }}@if (thing.waiting) {<span role="status">&nbsp;· {{ 'à confirmer' | translate }}</span>}
                      @for (alert of thing.alerts; track alert) {
                        <span class="kb-lamp-lost"><i class="bi bi-exclamation-triangle" aria-hidden="true"></i>{{ alert }}</span>
                      }
                    </div>
                  </div>
                  @if (thing.order; as order) {
                    <div class="form-check form-switch m-0">
                      <input
                        type="checkbox" role="switch" class="form-check-input" [checked]="thing.on"
                        [disabled]="!thing.reachable || !session.canManage() || orders.busy()" [attr.aria-label]="labels.turn(thing.one.name)"
                        (change)="toggle(thing.key, thing.one, order, $any($event.target).checked)"
                      />
                    </div>
                  }
                </div>
              }
              @if (card.lights > 1 && session.canManage()) {
                <button
                  type="button" class="kb-room-off" [disabled]="!card.lit || orders.busy()" [attr.aria-label]="labels.lightsOut(card.name)"
                  (click)="orders.lightsOut(card.name, card.placeId, card.roomId)"
                ><i class="bi bi-lightbulb-off" aria-hidden="true"></i>{{ card.lit ? ('Éteindre les lumières' | translate) : ('Lumières éteintes' | translate) }}</button>
              }
              @if (card.offline || (card.others && card.things.length)) {
                <a class="kb-room-more" [routerLink]="'/devices'" [queryParams]="card.params">
                  @if (card.offline) { <span class="kb-state off">{{ '{{count}} hors ligne' | translate: { count: card.offline } }}</span> }
                  @if (card.others && card.things.length) {
                    <span>{{ card.others === 1 ? ('1 autre appareil' | translate) : ('{{count}} autres appareils' | translate: { count: card.others }) }}</span>
                  }
                </a>
              } @else if (!card.things.length && !card.readings.length) {
                <p class="kb-room-more mb-0">{{ card.others === 1 ? ('1 appareil' | translate) : ('{{count}} appareils' | translate: { count: card.others }) }}</p>
              }
            </section>
          }
        </div>
      }
      @if (pages.total() > pages.size) {
        <kiwibi-pager [label]="'pièces' | translate" [current]="pages.page()" [total]="pages.total()" [size]="pages.size" (choose)="pages.choose($event)" />
      }
    </section>
  `,
})
export class RoomCards {
  private readonly catalog = inject(Catalog);
  private readonly clock = inject(Clock);
  private readonly park = inject(Park);
  private readonly rooms = inject(Rooms);
  protected readonly session = inject(Session);
  protected readonly orders = inject(QuickOrders);
  protected readonly isLight = isLight;
  protected readonly labels = { turn: (name: string) => t('{{name}} : marche ou arrêt', { name }), lightsOut: (name: string) => t('{{name}} : éteindre les lumières', { name }) };

  readonly cards = input.required<RoomCard[]>();

  private readonly ahead = signal<Record<string, Ahead>>({});
  private readonly postponed = signal(localStorage.getItem(later) !== null);

  protected readonly arranged = computed(() => !!this.rooms.all()?.length);
  /** Une seule invitation, discrète, à qui peut créer des pièces : seulement s'il y a de quoi ranger, et tant qu'on ne l'a pas remise à plus tard. */
  protected readonly inviting = computed(() =>
    !this.postponed() && this.session.isSuper() && !!this.rooms.all() && !this.arranged() && (this.park.deviceCount() ?? 0) > 1);

  /** Les lieux qui ont des pièces d'abord, puis par nom ; ce qui n'est pas rangé à la fin de son lieu. */
  private readonly sorted = computed(() => {
    const places = new Map((this.park.places() ?? []).map((p, index) => [p.id, index]));
    const name = (card: RoomCard) => this.rooms.find(card.roomId)?.name ?? '';
    return this.cards().filter((c) => places.has(c.placeId)).sort((a, b) =>
      +!this.split(a) - +!this.split(b) || places.get(a.placeId)! - places.get(b.placeId)! || +!a.roomId - +!b.roomId || name(a).localeCompare(name(b)));
  });
  protected readonly pages = localPages(this.sorted, 12);

  protected readonly groups = computed(() => {
    const several = (this.park.places()?.length ?? 0) > 1;
    const groups: { place: string; name: string | null; cards: ReturnType<RoomCards['view']>[] }[] = [];
    for (const card of this.pages.rows()) {
      const split = this.split(card);
      // Un lieu sans pièce n'a qu'une carte, à son nom : ils sont réunis, à part des pièces des autres.
      const place = split ? card.placeId : '';
      if (groups.at(-1)?.place !== place) {
        groups.push({ place, name: !several ? null : split ? this.park.placeName(card.placeId) : this.arranged() ? t('Autres lieux') : null, cards: [] });
      }
      groups.at(-1)!.cards.push(this.view(card, split));
    }
    return groups;
  });

  constructor() {
    // Une carte qui se décrit elle-même : son vocabulaire est relu s'il a changé.
    effect(() => {
      const things = this.cards().flatMap((c) => c.things);
      if (things.length) untracked(() => this.catalog.follow(things.map((one) => ({ id: one.deviceId, contractAt: one.contractAt }))));
    });
    // La carte a parlé : c'est elle qui a raison.
    effect(() => {
      const now = new Map(this.cards().flatMap((c) => c.things).map((one) => [keyOf(one), stateOf(one)]));
      untracked(() => this.ahead.update((all) => {
        const kept = Object.entries(all).filter(([key, { base }]) => now.get(key) === base);
        return kept.length === Object.keys(all).length ? all : Object.fromEntries(kept);
      }));
    });
  }

  protected notNow(): void {
    localStorage.setItem(later, '1');
    this.postponed.set(true);
  }

  protected async toggle(key: string, one: ThingInRoom, order: Order, on: boolean): Promise<void> {
    this.ahead.update((all) => ({ ...all, [key]: { base: stateOf(one), on, waiting: true } }));
    const data: Values = { [order.parameters[0].code]: on ? 'on' : 'off', ...(one.element ? { [elementKey]: one.element.id } : {}) };
    const text = on ? t('en marche') : t("à l'arrêt");
    const settled = (done: boolean) => (done ? this.confirm(key) : this.forget(key));
    if (!(await this.orders.send({ id: one.deviceId, name: one.name }, order, data, text, settled))) this.forget(key);
  }

  private confirm(key: string): void {
    this.ahead.update((all) => (all[key] ? { ...all, [key]: { ...all[key], waiting: false } } : all));
  }

  private forget(key: string): void {
    this.ahead.update(({ [key]: _, ...others }) => others);
  }

  /** Ce lieu a des pièces : une carte pour chacune. */
  private split(card: RoomCard): boolean {
    return this.rooms.in(card.placeId).length > 0;
  }

  private view(card: RoomCard, split: boolean) {
    const room = this.rooms.find(card.roomId);
    const readings = card.readings.map((r) => this.reading(r));
    return {
      ...card,
      key: `${card.placeId}/${card.roomId ?? ''}`,
      name: room?.name ?? (split ? t('Sans affectation') : this.park.placeName(card.placeId)),
      icon: room ? iconOfRoom(room) : split ? 'bi-question-circle' : 'bi-geo-alt',
      params: room ? { room: room.id } : { place: card.placeId },
      readings,
      // Le même âge pour toutes : il ne se dit qu'une fois.
      age: readings.every((r) => r.age === readings[0].age) ? readings[0]?.age ?? null : null,
      things: card.things.map((one) => this.thing(one)),
    };
  }

  private reading(reading: Reading) {
    const old = this.clock.now() - Date.parse(reading.at) > fresh;
    return { metric: reading.metric, icon: icons[reading.metric.split('.')[0]] ?? null, name: this.catalog.all().name(reading.metric), text: this.catalog.all().measure(reading), age: old ? ago(reading.at, this.clock.now()) : null };
  }

  private thing(one: ThingInRoom) {
    const key = keyOf(one);
    const choice = this.ahead()[key];
    const words = this.catalog.of(one.deviceId);
    const waiting = !!choice?.waiting;
    const kind = one.element && words.kind(one.element.kind);
    if (one.element) {
      const element = choice ? { ...one.element, state: { ...one.element.state, on: choice.on ? 'on' : 'off' } } : one.element;
      if (!kind) return { key, one, waiting, reachable: one.online, icon: 'bi-cpu', color: null, on: false, order: null, alerts: [], text: '' };
      const bulb = bulbOf(kind, element);
      const reachable = one.online && !bulb.lost;
      return {
        key, one, waiting, reachable, icon: iconOf(kind, this.catalog.categories(), bulb.lit), color: reachable ? bulb.light : null, on: bulb.lit,
        order: bulb.on, alerts: bulb.alerts, text: one.online ? bulb.text : t('Hors ligne'),
      };
    }
    if (!one.switches) {
      const said = one.last ? t('{{what}} · {{when}}', { what: words.name(one.last.signal), when: ago(one.last.at, this.clock.now()) }) : t('En ligne');
      return {
        key, one, waiting, reachable: one.online, icon: one.kind.icon, color: null, on: false, order: null, alerts: [] as string[],
        text: one.online ? said : t('Hors ligne'),
      };
    }
    const on = choice?.on ?? one.on;
    const text = !one.online ? t('Hors ligne') : on === null ? t('État pas encore connu') : on ? t('En marche') : t("À l'arrêt");
    return {
      key, one, waiting, reachable: one.online, icon: one.kind.icon, color: null, on: !!on,
      order: words.order('switch') ?? null, alerts: [] as string[], text,
    };
  }
}

const keyOf = (one: ThingInRoom) => `${one.deviceId}/${one.element?.id ?? ''}`;
const stateOf = (one: ThingInRoom): boolean | null =>
  one.element ? (one.element.state?.['on'] ? one.element.state['on'] === 'on' : null) : one.on;
