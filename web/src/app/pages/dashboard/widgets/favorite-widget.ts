import { Component, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { Catalog, Order, Values, settingOf, summary, withChoices } from '../../../core/catalog';
import { bulbOf, elementKey, iconOf, isLight } from '../../../core/elements';
import { Favorites } from '../../../core/favorites';
import { HomeSize } from '../../../core/home-layout';
import { Park } from '../../../core/park';
import { QuickOrders } from '../../../core/quick-orders';
import { Session } from '../../../core/session';
import { t } from '../../../core/translation';
import { Dialogs } from '../../../shared/dialogs';
import { OrderControl } from '../../devices/order-control';
import { FavoriteDialog } from '../favorite-dialog';
import { HomeBoard, isSwitch, isTall, keyOfSwitch, stateOfFavorite } from '../home-board';

/** Un favori : un interrupteur pour ce qui s'allume, un bouton pour un geste, le réglage lui-même s'il a la place. */
@Component({
  selector: 'kiwibi-favorite-widget',
  imports: [OrderControl, RouterLink, TranslatePipe],
  template: `
    @if (view(); as row) {
      <div class="kb-tile-act" [class.off]="!row.reachable">
        <span
          class="kb-tile-icon" [class.lit]="row.light" [class.on-dark]="row.light && !isLight(row.light)"
          [style.background-color]="row.light ? '#' + row.light : null" aria-hidden="true"
        ><i class="bi" [class]="row.icon"></i></span>
        @if (row.toggle; as toggle) {
          <div class="form-check form-switch m-0">
            <input
              type="checkbox" role="switch" class="form-check-input" [checked]="row.on" [disabled]="orders.busy() || !row.reachable || !session.canManage()"
              [attr.aria-label]="row.label" (change)="turn(toggle, $any($event.target).checked)"
            />
          </div>
        } @else { <span></span> }
        <div class="what">
          <a class="kb-name" [routerLink]="['/devices', row.one.deviceId]" [queryParams]="{ tab: 'orders' }">{{ row.name }}</a>
          <small>
            {{ row.text }}@if (row.waiting) {<span role="status">&nbsp;· {{ 'à confirmer' | translate }}</span>}
            @for (alert of row.alerts; track alert) {
              <span class="kb-lamp-lost"><i class="bi bi-exclamation-triangle" aria-hidden="true"></i>{{ alert }}</span>
            }
          </small>
        </div>
      </div>
      @if (row.inline; as order) {
        <div class="kb-tile-body">
          <kiwibi-order
            [order]="order" [device]="row.one.deviceId" [state]="row.one.state" [locked]="!session.canManage()"
            [disabled]="orders.busy() || !row.one.online" [send]="send"
          />
        </div>
      } @else if (row.opens; as order) {
        <div class="kb-tile-body">
          <button type="button" class="btn btn-plain w-100" [disabled]="orders.busy() || !row.one.online || !session.canManage()" (click)="open(order)">{{ order.name }}…</button>
        </div>
      } @else if (row.gone) {
        <div class="kb-tile-body small">
          <span class="text-secondary">{{ "Ce favori n'existe plus sur l'appareil." | translate }}</span>
          <button type="button" class="btn btn-link btn-sm px-0" (click)="favorites.toggle(row.one.deviceId, row.one.type, row.one.elementId, row.name)">{{ 'Retirer des favoris' | translate }}</button>
        </div>
      }
    }
  `,
})
export class FavoriteWidget {
  readonly id = input.required<string>();
  readonly size = input.required<HomeSize>();

  private readonly catalog = inject(Catalog);
  private readonly dialogs = inject(Dialogs);
  private readonly park = inject(Park);
  protected readonly favorites = inject(Favorites);
  protected readonly orders = inject(QuickOrders);
  protected readonly session = inject(Session);
  protected readonly isLight = isLight;

  private readonly one = computed(() => this.favorites.all().find((f) => f.id === this.id()) ?? null);
  private readonly ahead = inject(HomeBoard).ahead;

  protected readonly view = computed(() => {
    const one = this.one();
    if (!one) return null;
    const place = this.park.placeName(one.placeId);
    const choice = this.ahead.of(keyOfSwitch(one.deviceId, one.elementId));
    const shared = {
      one, waiting: !!choice?.waiting, reachable: one.online, light: null as string | null, on: false, toggle: null as Order | null, label: '',
      alerts: [] as string[], inline: null as Order | null, opens: null as Order | null, gone: false,
    };
    const say = (...words: string[]) => [place, ...(one.online ? words : [t('Hors ligne')])].filter(Boolean).join(' · ');
    if (one.elementId !== null) {
      const kind = this.catalog.contractOf(one.deviceId)?.kinds?.find((k) => k.kind === one.type);
      if (!kind || !one.element) return { ...shared, name: one.deviceName, text: place, icon: 'bi-question-circle', gone: true };
      const element = choice ? { ...one.element, state: { ...one.element.state, on: choice.on ? 'on' : 'off' } } : one.element;
      const bulb = bulbOf(kind, element);
      const reachable = one.online && !bulb.lost;
      return {
        ...shared, name: bulb.name, text: say(bulb.text), icon: iconOf(kind, this.catalog.categories(), bulb.lit), light: reachable ? bulb.light : null, on: bulb.lit,
        reachable, toggle: bulb.on, label: bulb.on ? t('{{order}} : {{bulb}}', { order: bulb.on.name, bulb: bulb.name }) : '', alerts: bulb.alerts,
      };
    }
    const order = this.catalog.of(one.deviceId).order(one.type);
    if (!order) return { ...shared, name: one.deviceName, text: place, icon: one.kind.icon, gone: true };
    if (isSwitch(order)) {
      const on = choice?.on ?? stateOfFavorite(one);
      return {
        ...shared, name: one.deviceName, text: say(on === null ? t('État pas encore connu') : on ? t('En marche') : t("À l'arrêt")), icon: one.kind.icon, on: !!on,
        toggle: order, label: t('{{device}} : {{what}}', { device: one.deviceName, what: order.name }),
      };
    }
    // Une seule colonne : le réglage s'ouvre dans une fenêtre, et la tuile dit où il en est.
    const narrow = order.parameters.length > 0 && (this.size() === 1 || isTall(order, one));
    const setting = narrow && settingOf(order, one.state);
    return {
      ...shared, name: one.deviceName, text: say(...(setting ? [summary(withChoices(order, one.state), setting)].filter(Boolean) : [])), icon: one.kind.icon,
      inline: narrow ? null : order, opens: narrow ? order : null,
    };
  });

  protected readonly send = (order: Order, data: Values): Promise<boolean> => this.orders.send(this.device(), order, data);

  protected turn(order: Order, on: boolean): Promise<void> {
    const [one, { name }] = [this.one()!, this.view()!];
    const element = one.elementId;
    const data: Values = { [order.parameters[0].code]: on ? 'on' : 'off', ...(element ? { [elementKey]: element } : {}) };
    const text = element ? (on ? t('{{bulb}} : allumée', { bulb: name }) : t('{{bulb}} : éteinte', { bulb: name })) : on ? t('en marche') : t("à l'arrêt");
    return this.ahead.choose(keyOfSwitch(one.deviceId, element), stateOfFavorite(one), on, (settled) => this.orders.send(this.device(), order, data, text, settled));
  }

  protected open(order: Order): void {
    const one = this.one()!;
    void this.dialogs.open(FavoriteDialog, { heading: `${one.deviceName} · ${order.name}`, order, device: one.deviceId, state: one.state, send: this.send });
  }

  private device() {
    return { id: this.one()!.deviceId, name: this.one()!.deviceName };
  }
}
