import { CdkDrag, CdkDragDrop, CdkDragHandle, CdkDropList, moveItemInArray } from '@angular/cdk/drag-drop';
import { Component, ElementRef, Injector, afterNextRender, afterRenderEffect, computed, effect, inject, signal, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Catalog, Order, Values } from '../../core/catalog';
import { bulbOf, elementKey, iconOf, isLight, lightOf } from '../../core/elements';
import { Favorite, Favorites } from '../../core/favorites';
import { Park } from '../../core/park';
import { QuickOrders } from '../../core/quick-orders';
import { refreshOnChange } from '../../core/refresh';
import { Session } from '../../core/session';
import { Dialogs } from '../../shared/dialogs';
import { OrderControl } from '../devices/order-control';
import { FavoriteDialog } from './favorite-dialog';
import { t } from '../../core/translation';
import { TranslatePipe } from '@ngx-translate/core';

/** Un réglage trop haut pour une carte : un message, un dessin, un long formulaire. Il s'ouvre dans une fenêtre. */
const tall = (order: Order) => order.parameters.length > 3 || order.parameters.some((p) => p.kind === 'text' || p.kind === 'drawing');

/**
 * Ce que chacun garde sur son tableau de bord : un réglage ou un bouton d'appareil, commandé comme sur sa page, ou une
 * ampoule, avec son interrupteur. Rien ne s'affiche s'il n'y en a pas. « Réorganiser » réduit les cartes, qui se
 * déplacent alors par leur poignée (au doigt, après un court appui) ou, poignée choisie, par les touches fléchées.
 */
@Component({
  selector: 'kiwibi-favorites',
  imports: [CdkDrag, CdkDragHandle, CdkDropList, OrderControl, RouterLink, TranslatePipe],
  providers: [QuickOrders],
  template: `
    @if (rows().length) {
      <section class="card kb-favorites-card" id="favoris" aria-labelledby="favorites-title">
        <div class="card-header kb-head">
          <h2 class="h3 mb-0" id="favorites-title">{{ 'Favoris' | translate }}</h2>
          @if (editing()) {
            <div class="d-flex gap-2">
              <button type="button" class="btn btn-plain btn-sm" [disabled]="saving()" (click)="editing.set(false)">{{ 'Annuler' | translate }}</button>
              <button type="button" class="btn btn-primary btn-sm" [disabled]="saving()" (click)="finish()">{{ 'Terminé' | translate }}</button>
            </div>
          } @else if (rows().length > 1) {
            <button type="button" class="btn btn-link btn-sm" (click)="edit()">
              <i class="bi bi-arrows-move me-1" aria-hidden="true"></i>{{ 'Réorganiser' | translate }}
            </button>
          }
        </div>
        @if (editing()) {
          <p class="kb-favorites-hint" id="favorites-hint">
            <i class="bi bi-info-circle me-1" aria-hidden="true"></i>{{ 'Faites glisser un favori par sa poignée pour le changer de place.' | translate }}
          </p>
        }
        <ul
          class="kb-favorites" [class.editing]="editing()" cdkDropList cdkDropListOrientation="mixed"
          [cdkDropListDisabled]="!editing()" (cdkDropListDropped)="drop($event)"
        >
          @for (row of rows(); track row.one.id; let index = $index) {
            <li
              class="kb-favorite" [attr.aria-label]="row.title" [attr.data-favorite]="row.one.id"
              cdkDrag cdkDragPreviewContainer="parent" [cdkDragStartDelay]="{ touch: 250, mouse: 0 }"
            >
              @if (editing()) {
                <button
                  type="button" class="kb-grip" cdkDragHandle
                  [attr.aria-label]="labels.move(row.title, index + 1, rows().length)"
                  aria-describedby="favorites-hint" (keydown)="step($event, row.one.id)"
                ><i class="bi bi-grip-vertical" aria-hidden="true"></i></button>
              }
              <div class="kb-favorite-head">
                <div>
                  @if (editing()) {
                    <strong class="d-block text-break">{{ row.one.deviceName }}</strong>
                  } @else {
                    <a class="text-break" [routerLink]="['/devices', row.one.deviceId]" [queryParams]="{ tab: 'orders' }">{{ row.one.deviceName }}</a>
                  }
                  <div class="small text-secondary">{{ row.place }}@if (!row.one.online) { · {{ 'Hors ligne' | translate }} }</div>
                  @if (editing()) {
                    <div class="small text-break">{{ row.what }}</div>
                  }
                </div>
                @if (!editing()) {
                  <button
                    type="button" class="kb-star" [title]="'Retirer des favoris' | translate"
                    [attr.aria-label]="labels.remove(row.title)" (click)="remove(row.one, row.title)"
                  ><i class="bi bi-star-fill" aria-hidden="true"></i></button>
                }
              </div>
              <!-- En mode « Réorganiser », la carte se réduit à son nom : rien ne s'envoie par erreur. -->
              @if (!editing() && row.order; as order) {
                <div class="kb-favorite-body">
                  @if (row.tall && session.canManage()) {
                    <button type="button" class="btn btn-plain w-100" [disabled]="busy() || !row.one.online" (click)="open(row.one, order, row.send)">
                      {{ order.name }}…
                    </button>
                  } @else {
                    <kiwibi-order
                      [order]="order" [device]="row.one.deviceId" [state]="row.one.state" [locked]="!session.canManage()"
                      [disabled]="busy() || !row.one.online" [send]="row.send"
                    />
                  }
                </div>
              } @else if (!editing() && row.bulb; as bulb) {
                <div class="kb-favorite-bulb kb-favorite-body">
                  <span
                    class="kb-bulb" [class.lit]="bulb.light" [class.on-dark]="bulb.light && !isLight(bulb.light)"
                    [style.background-color]="bulb.light ? '#' + bulb.light : null" aria-hidden="true"
                  ><i class="bi" [class]="bulb.icon"></i></span>
                  <div class="flex-grow-1">
                    <strong class="text-break">{{ bulb.name }}</strong>
                    <div class="small text-secondary">
                      {{ bulb.text }}
                      @for (alert of bulb.alerts; track alert) {
                        <span class="kb-lamp-lost"><i class="bi bi-exclamation-triangle" aria-hidden="true"></i>{{ alert }}</span>
                      }
                    </div>
                  </div>
                  @if (bulb.on; as on) {
                    <div class="form-check form-switch m-0">
                      <input
                        #switcher type="checkbox" role="switch" class="form-check-input" [checked]="bulb.lit"
                        [disabled]="busy() || !row.one.online || !session.canManage() || bulb.lost"
                        [attr.aria-label]="labels.bulbSwitch(on.name, bulb.name)"
                        (change)="row.send(on, { value: switcher.checked ? 'on' : 'off' }, switcher.checked ? labels.lit(bulb.name) : labels.unlit(bulb.name))"
                      />
                    </div>
                  }
                </div>
              } @else if (!editing()) {
                <p class="small text-secondary mb-0">{{ "Ce favori n'existe plus sur l'appareil." | translate }}</p>
              }
            </li>
          }
        </ul>
      </section>
    }
  `,
})
export class FavoriteList {
  private readonly catalog = inject(Catalog);
  private readonly park = inject(Park);
  private readonly dialogs = inject(Dialogs);
  private readonly favorites = inject(Favorites);
  protected readonly session = inject(Session);
  protected readonly isLight = isLight;
  protected readonly labels = {
    move: (name: string, place: number, count: number) => t('Déplacer « {{name}} », place {{place}} sur {{count}}', { name, place, count }),
    remove: (name: string) => t('Retirer « {{name}} » des favoris', { name }),
    bulbSwitch: (order: string, bulb: string) => t('{{order}} : {{bulb}}', { order, bulb }),
    lit: (bulb: string) => t('{{bulb}} : allumée', { bulb }),
    unlit: (bulb: string) => t('{{bulb}} : éteinte', { bulb }),
  };

  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

  private readonly orders = inject(QuickOrders);
  protected readonly busy = this.orders.busy;
  /** Le mode « Réorganiser », et l'ordre en cours de choix : rien n'est gardé avant « Terminé ». */
  protected readonly editing = signal(false);
  protected readonly saving = signal(false);
  private readonly draft = signal<string[]>([]);

  protected readonly rows = computed(() => {
    const all = this.shown();
    if (!this.editing()) return all;
    const place = new Map(this.draft().map((id, index) => [id, index]));
    return [...all].sort((a, b) => (place.get(a.one.id) ?? Infinity) - (place.get(b.one.id) ?? Infinity));
  });

  private readonly shown = computed(() => this.favorites.all().map((one) => {
    const send = (order: Order, data: Values, text?: string) => this.orders.send({ id: one.deviceId, name: one.deviceName }, order, data, text);
    const place = this.park.placeName(one.placeId);
    if (one.elementId === null) {
      const order = this.catalog.of(one.deviceId).order(one.type);
      const what = order?.name ?? one.type;
      return { one, place, send, title: t('{{device}} : {{what}}', { device: one.deviceName, what }), what, order, tall: !!order && tall(order), bulb: null };
    }
    const kind = this.catalog.contractOf(one.deviceId)?.kinds?.find((k) => k.kind === one.type);
    const element = one.element;
    if (!kind || !element) return { one, place, send, title: one.deviceName, what: one.type, order: null, tall: false, bulb: null };
    const bulb = { ...bulbOf(kind, element), icon: iconOf(kind, this.catalog.categories(), !!lightOf(element.state)) };
    const name = bulb.name;
    return {
      one, place, title: name, what: kind.name && kind.name !== name ? t('{{kind}} « {{name}} »', { kind: kind.name, name }) : name, order: null, tall: false,
      send: (order: Order, data: Values, text?: string) => this.orders.send({ id: one.deviceId, name: one.deviceName }, order, { ...data, [elementKey]: element.id }, text),
      bulb,
    };
  }));

  constructor() {
    refreshOnChange(() => this.favorites.list.reload(), 1000);
    // Une carte qui se décrit elle-même : son vocabulaire est relu s'il a changé.
    effect(() => {
      const list = this.favorites.all();
      if (list.length) untracked(() => this.catalog.follow(list.map((f) => ({ id: f.deviceId, contractAt: f.contractAt }))));
    });
    // Ouvert par le raccourci « Favoris » de l'icône : on y descend une fois qu'ils sont là.
    const host = this.host;
    let arrived = location.hash !== '#favoris';
    afterRenderEffect(() => {
      if (arrived || !this.rows().length) return;
      arrived = true;
      host.nativeElement.scrollIntoView({ block: 'start' });
    });
  }

  protected edit(): void {
    this.draft.set(this.shown().map((row) => row.one.id));
    this.editing.set(true);
  }

  protected drop(event: CdkDragDrop<unknown>): void {
    this.move(event.previousIndex, event.currentIndex);
  }

  /** Au clavier : la poignée choisie, chaque flèche la déplace d'une place ; elle garde la main pour continuer. */
  protected step(event: KeyboardEvent, id: string): void {
    const by = ({ ArrowLeft: -1, ArrowUp: -1, ArrowRight: 1, ArrowDown: 1 } as Record<string, number>)[event.key];
    if (!by) return;
    event.preventDefault();
    const from = this.draft().indexOf(id);
    this.move(from, Math.max(0, Math.min(this.draft().length - 1, from + by)));
    afterNextRender(() => this.host.nativeElement.querySelector<HTMLElement>(`[data-favorite="${id}"] .kb-grip`)?.focus(), {
      injector: this.injector,
    });
  }

  private move(from: number, to: number): void {
    this.draft.update((ids) => {
      const next = [...ids];
      moveItemInArray(next, from, to);
      return next;
    });
  }

  protected async finish(): Promise<void> {
    this.saving.set(true);
    const done = await this.favorites.arrange(this.draft());
    this.saving.set(false);
    if (done) this.editing.set(false);
  }

  protected open(one: Favorite, order: Order, send: (order: Order, data: Values) => Promise<boolean>): void {
    void this.dialogs.open(FavoriteDialog, {
      heading: `${one.deviceName} · ${order.name}`, order, device: one.deviceId, state: one.state, send,
    });
  }

  protected remove(one: Favorite, title: string): Promise<void> {
    return this.favorites.toggle(one.deviceId, one.type, one.elementId, title);
  }
}
