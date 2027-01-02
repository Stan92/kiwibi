import { httpResource } from '@angular/common/http';
import { Component, computed, inject, linkedSignal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { Folded } from '../../core/folded';
import { latest } from '../../core/latest';
import { localPages } from '../../core/local-pages';
import { Park } from '../../core/park';
import { Rooms, Thing, iconOfRoom } from '../../core/rooms';
import { Session } from '../../core/session';
import { Toasts } from '../../core/toasts';
import { t } from '../../core/translation';
import { Dialogs } from '../../shared/dialogs';
import { Fold } from '../../shared/fold';
import { Pager } from '../../shared/pager';
import { RoomPick } from './room-pick';

/** L'onglet « Rangement » des appareils : chaque carte, et ses objets sous elle. Un appareil ne montre que sa pièce ; la toucher ouvre une fenêtre où en choisir une autre, gardée aussitôt. */
@Component({
  selector: 'kiwibi-tidy',
  host: { class: 'kb-panel' },
  imports: [Fold, Pager, RouterLink, TranslatePipe],
  templateUrl: './tidy.html',
})
export class Tidy {
  private readonly dialogs = inject(Dialogs);
  private readonly toasts = inject(Toasts);
  private readonly folded = inject(Folded);
  protected readonly session = inject(Session);
  protected readonly park = inject(Park);
  protected readonly rooms = inject(Rooms);

  private readonly resource = httpResource<Thing[]>(() => '/api/rooms/things');
  private readonly received = latest(this.resource);
  protected readonly failed = computed(() => !!this.resource.error() || this.park.failed());
  protected readonly loaded = computed(() => !!this.received() && !!this.park.places() && !!this.rooms.all());
  /** Rangé sous le doigt : l'ordre reçu ne bouge plus, un appareil ne s'échappe pas dès qu'il a sa pièce. */
  private readonly things = linkedSignal(() => this.received() ?? []);
  protected readonly left = computed(() => this.things().filter((one) => !one.roomId).length);
  /** Chaque carte avec ses objets : une page n'en sépare jamais. */
  private readonly cards = computed(() => {
    const cards = new Map<string, { card: Thing; objects: Thing[] }>();
    for (const one of this.things()) {
      if (one.element) cards.get(one.deviceId)?.objects.push(one);
      else cards.set(one.deviceId, { card: one, objects: [] });
    }
    return [...cards.values()];
  });
  protected readonly pages = localPages(this.cards);

  private readonly several = computed(() => (this.park.places()?.length ?? 0) > 1);
  protected readonly rows = computed(() => this.pages.rows().flatMap(({ card, objects }) => [
    { ...this.row(card), objects: objects.length, left: objects.filter((one) => !one.roomId).length },
    ...(this.folded.has(card.deviceId) ? [] : objects.map((one) => ({ ...this.row(one), objects: 0, left: 0 }))),
  ]));

  private row(thing: Thing) {
    const room = this.rooms.find(thing.roomId);
    return {
      thing, key: keyOf(thing), placed: !!room,
      detail: [this.several() && !thing.element && this.park.placeName(thing.placeId), thing.neverSeen && t('Jamais connecté')].filter(Boolean).join(' · '),
      now: room?.name ?? t('Sans affectation'),
      icon: room ? iconOfRoom(room) : 'bi-house',
    };
  }

  protected async pick({ thing, key }: { thing: Thing; key: string }): Promise<void> {
    const dialog = await this.dialogs.open(RoomPick, { thing });
    if (dialog.done && dialog.roomId !== thing.roomId) {
      this.things.update((all) => all.map((one) => (keyOf(one) === key ? { ...one, roomId: dialog.roomId } : one)));
      this.toasts.success(t('{{name}} : {{room}}', { name: thing.name, room: dialog.label }));
    }
    document.getElementById(`room-${key}`)?.focus();
  }

  protected reload(): void {
    this.resource.reload();
    this.park.reload();
    this.rooms.reload();
  }
}

const keyOf = (thing: Thing): string => `${thing.deviceId}/${thing.element ?? ''}`;
