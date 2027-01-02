import { Component, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { Catalog, Order, Values } from '../../../core/catalog';
import { Clock } from '../../../core/clock';
import { bulbOf, elementKey, iconOf, isLight } from '../../../core/elements';
import { ago } from '../../../core/format';
import { Reading, RoomCard, ThingInRoom } from '../../../core/home';
import { QuickOrders } from '../../../core/quick-orders';
import { Session } from '../../../core/session';
import { t } from '../../../core/translation';
import { Described, HomeBoard, keyOfSwitch, stateOfThing } from '../home-board';

/** Une mesure plus ancienne ne dit rien du présent : son âge est écrit à côté. */
const fresh = 3_600_000;
/** Les mesures qu'un picto suffit à reconnaître ; les autres se disent en toutes lettres. */
const icons: Record<string, string> = { temperature: 'bi-thermometer-half', humidity: 'bi-droplet' };

/** La place qu'il lui faut, en points, avec l'écart qui suit : son titre, ses appareils, ses liens. */
export const heightOfRoom = ({ things, others, offline, lights }: RoomCard): number =>
  80 + things.length * 60 + (lights > 1 ? 44 : 0) + (offline || others ? 38 : 0);

/** Une pièce : la température, et ce qui s'allume, commandé sur place. Toucher le titre ouvre ses appareils. */
@Component({
  selector: 'kiwibi-room-widget',
  imports: [RouterLink, TranslatePipe],
  template: `
    <a class="kb-room-head" routerLink="/devices" [queryParams]="params()">
      <i class="bi" [class]="shown().icon" aria-hidden="true"></i>
      <span class="kb-shrink flex-grow-1">
        <strong class="text-break">{{ shown().name }}</strong>
        @if (shown().text || readings().length) {
          <span class="kb-room-readings">
            @if (shown().text) { <span>{{ shown().text }}</span>&ngsp; }
            @for (reading of readings(); track reading.metric) {
              <span [title]="reading.name">@if (reading.icon) { <i class="bi" [class]="reading.icon" aria-hidden="true"></i><span class="visually-hidden">{{ reading.name }}&ngsp;</span> } @else { {{ reading.name }} } <b>{{ reading.text }}</b>@if (reading.age && !age()) {&ngsp;{{ reading.age }}}</span>
            }
            @if (age()) { <span>&ngsp;{{ age() }}</span> }
          </span>
        }
      </span>
      <i class="bi bi-chevron-right" aria-hidden="true"></i>
    </a>
    @for (thing of things(); track thing.key) {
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
              [disabled]="!thing.reachable || !session.canManage() || orders.busy()" [attr.aria-label]="'{{name}} : marche ou arrêt' | translate: { name: thing.one.name }"
              (change)="toggle(thing.key, thing.one, order, $any($event.target).checked)"
            />
          </div>
        }
      </div>
    }
    @if (card().lights > 1 && session.canManage()) {
      <button
        type="button" class="kb-room-off" [disabled]="!card().lit || orders.busy()" [attr.aria-label]="'{{name}} : éteindre les lumières' | translate: { name: shown().name }"
        (click)="orders.lightsOut(shown().name, card().placeId, card().roomId)"
      ><i class="bi bi-lightbulb-off" aria-hidden="true"></i>{{ card().lit ? ('Éteindre les lumières' | translate) : ('Lumières éteintes' | translate) }}</button>
    }
    @if (card().offline || card().others || !card().things.length) {
      <a class="kb-room-more" routerLink="/devices" [queryParams]="params()">
        @if (card().offline) { <span class="kb-state off">{{ '{{count}} hors ligne' | translate: { count: card().offline } }}</span> }
        @if (card().others && card().things.length) {
          <span>{{ 'Voir les {{count}} appareils' | translate: { count: card().others + card().things.length } }}</span>
        } @else if (card().others) {
          <span>{{ card().others === 1 ? ('1 appareil' | translate) : ('{{count}} appareils' | translate: { count: card().others }) }}</span>
        }
      </a>
    }
  `,
})
export class RoomWidget {
  readonly card = input.required<RoomCard>();
  readonly shown = input.required<Described>();

  private readonly catalog = inject(Catalog);
  private readonly clock = inject(Clock);
  protected readonly orders = inject(QuickOrders);
  protected readonly session = inject(Session);
  protected readonly isLight = isLight;
  private readonly ahead = inject(HomeBoard).ahead;

  protected readonly params = computed(() => (this.card().roomId ? { room: this.card().roomId } : { place: this.card().placeId }));
  protected readonly readings = computed(() => this.card().readings.map((r) => this.reading(r)));
  /** Le même âge pour toutes : il ne se dit qu'une fois. */
  protected readonly age = computed(() => {
    const [first, ...others] = this.readings();
    return first && others.every((r) => r.age === first.age) ? first.age : null;
  });
  protected readonly things = computed(() => this.card().things.map((one) => this.thing(one)));

  protected toggle(key: string, one: ThingInRoom, order: Order, on: boolean): Promise<void> {
    const data: Values = { [order.parameters[0].code]: on ? 'on' : 'off', ...(one.element ? { [elementKey]: one.element.id } : {}) };
    return this.ahead.choose(key, stateOfThing(one), on, (settled) =>
      this.orders.send({ id: one.deviceId, name: one.name }, order, data, on ? t('en marche') : t("à l'arrêt"), settled));
  }

  private reading(reading: Reading) {
    const old = this.clock.now() - Date.parse(reading.at) > fresh;
    return { metric: reading.metric, icon: icons[reading.metric.split('.')[0]] ?? null, name: this.catalog.all().name(reading.metric), text: this.catalog.all().measure(reading), age: old ? ago(reading.at, this.clock.now()) : null };
  }

  private thing(one: ThingInRoom) {
    const key = keyOfSwitch(one.deviceId, one.element?.id);
    const choice = this.ahead.of(key);
    const words = this.catalog.of(one.deviceId);
    const shared = { key, one, waiting: !!choice?.waiting, reachable: one.online, icon: one.kind.icon, color: null as string | null, on: false, order: null as Order | null, alerts: [] as string[] };
    if (one.element) {
      const kind = words.kind(one.element.kind);
      const element = choice ? { ...one.element, state: { ...one.element.state, on: choice.on ? 'on' : 'off' } } : one.element;
      if (!kind) return { ...shared, icon: 'bi-cpu', text: '' };
      const bulb = bulbOf(kind, element);
      const reachable = one.online && !bulb.lost;
      return {
        ...shared, reachable, icon: iconOf(kind, this.catalog.categories(), bulb.lit), color: reachable ? bulb.light : null, on: bulb.lit,
        order: bulb.on, alerts: bulb.alerts, text: one.online ? bulb.text : t('Hors ligne'),
      };
    }
    if (!one.switches) {
      const said = one.last ? t('{{what}} · {{when}}', { what: words.name(one.last.signal), when: ago(one.last.at, this.clock.now()) }) : t('En ligne');
      return { ...shared, text: one.online ? said : t('Hors ligne') };
    }
    const on = choice?.on ?? one.on;
    const text = !one.online ? t('Hors ligne') : on === null ? t('État pas encore connu') : on ? t('En marche') : t("À l'arrêt");
    return { ...shared, on: !!on, order: words.order('switch') ?? null, text };
  }
}
