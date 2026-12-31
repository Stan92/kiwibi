import { httpResource } from '@angular/common/http';
import { Component, Signal, computed, inject, input, model } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { Values } from '../core/catalog';
import { latest } from '../core/latest';
import { Park } from '../core/park';
import { Room, RoomLight, RoomTarget, Rooms, iconOfRoom, lightsOf } from '../core/rooms';
import { lightsOrder } from '../core/scenarios';
import { Scenes, lookOf } from '../core/scenes';
import { t } from '../core/translation';

/** Les lumières de tous les lieux visibles, lues au moment où un écran en a besoin. Null tant que rien n'est arrivé. */
export const roomLights = (): Signal<RoomLight[] | null> => latest(httpResource<RoomLight[]>(() => '/api/rooms/lights'));

/** Ce que l'on commande : les lumières d'une pièce, un seul appareil, ou tous ceux d'une ambiance. */
export type Aim = 'room' | 'device' | 'scene';

/** « Une pièce » d'abord pour qui a rangé des lumières ; sinon, l'écran habituel. */
export const firstAim = (lights: RoomLight[] | null): Aim => (lights?.some((one) => one.roomId) ? 'room' : 'device');

interface Chip {
  target: RoomTarget;
  name: string;
  icon: string;
  empty: boolean;
}

/** « Quoi ? » : une pièce, un appareil ou une ambiance ; puis, pour une pièce, laquelle, et s'il faut allumer ou éteindre ; pour une ambiance, laquelle. */
@Component({
  selector: 'kiwibi-room-fields',
  imports: [TranslatePipe],
  template: `
    @if (choosable()) {
      <div>
        <div class="form-label" id="aim-title">{{ 'Quoi ?' | translate }}</div>
        <div class="btn-group w-100" role="group" aria-labelledby="aim-title">
          @if (lights().length || aim() === 'room') {
            <button type="button" class="btn btn-plain px-1" [class.active]="aim() === 'room'" [attr.aria-pressed]="aim() === 'room'" (click)="aim.set('room')"><i class="bi bi-house me-1" aria-hidden="true"></i>{{ 'Une pièce' | translate }}</button>
          }
          <button type="button" class="btn btn-plain px-1" [class.active]="aim() === 'device'" [attr.aria-pressed]="aim() === 'device'" (click)="aim.set('device')"><i class="bi bi-cpu me-1" aria-hidden="true"></i>{{ 'Un appareil' | translate }}</button>
          @if (scenes.all()?.length || aim() === 'scene') {
            <button type="button" class="btn btn-plain px-1" [class.active]="aim() === 'scene'" [attr.aria-pressed]="aim() === 'scene'" (click)="aim.set('scene')"><i class="bi bi-stars me-1" aria-hidden="true"></i>{{ 'Une ambiance' | translate }}</button>
          }
        </div>
      </div>
    }
    @if (aim() === 'scene') {
      <div>
        <div class="form-label" id="scene-title">{{ 'Quelle ambiance ?' | translate }}</div>
        @for (place of moods(); track place.id) {
          @if (moods().length > 1) { <div class="small text-secondary mt-2 mb-1" [id]="'scene-place-' + place.id">{{ place.name }}</div> }
          <div class="kb-chips" role="group" [attr.aria-labelledby]="moods().length > 1 ? 'scene-title scene-place-' + place.id : 'scene-title'">
            @for (one of place.scenes; track one.id) {
              <button type="button" class="btn btn-plain btn-sm" [class.active]="one.id === scene()" [attr.aria-pressed]="one.id === scene()" (click)="scene.set(one.id)"
              ><i class="bi me-1" [class]="lookOf(one.icon).icon" aria-hidden="true"></i>{{ one.name }}</button>
            }
          </div>
        }
        <p class="form-text mb-0">{{ "Elle partira telle qu'elle sera à ce moment-là : la modifier sur l'accueil suffit." | translate }}</p>
      </div>
    }
    @if (aim() === 'room') {
      <div>
        <div class="form-label" id="room-title">{{ 'Les lumières de quelle pièce ?' | translate }}</div>
        @for (place of places(); track place.id) {
          @if (places().length > 1) { <div class="small text-secondary mt-2 mb-1" [id]="'room-place-' + place.id">{{ place.name }}</div> }
          <div class="kb-chips" role="group" [attr.aria-labelledby]="places().length > 1 ? 'room-title room-place-' + place.id : 'room-title'">
            @for (chip of place.chips; track chip.target.roomId) {
              <button
                type="button" class="btn btn-plain btn-sm" [class.active]="isChosen(chip)" [attr.aria-pressed]="isChosen(chip)"
                [disabled]="chip.empty && !isChosen(chip)" (click)="room.set(chip.target)"
              ><i class="bi me-1" [class]="chip.icon" aria-hidden="true"></i>{{ chip.name }}@if (chip.empty) { <small>&nbsp;· {{ 'sans lumière' | translate }}</small> }</button>
            }
          </div>
        }
      </div>
      @if (turnable()) {
      <div>
        <div class="form-label" id="turn-title">{{ 'Faire quoi ?' | translate }}</div>
        <div class="btn-group w-100" role="group" aria-labelledby="turn-title">
          <button type="button" class="btn btn-plain" [class.active]="on() === 'on'" [attr.aria-pressed]="on() === 'on'" (click)="turn('on')"><i class="bi bi-lightbulb me-1" aria-hidden="true"></i>{{ 'Allumer' | translate }}</button>
          <button type="button" class="btn btn-plain" [class.active]="on() === 'off'" [attr.aria-pressed]="on() === 'off'" (click)="turn('off')"><i class="bi bi-lightbulb-off me-1" aria-hidden="true"></i>{{ 'Éteindre' | translate }}</button>
        </div>
      </div>
      }
      @if (now(); as names) {
        <div class="kb-room-lights" role="status">
          <strong>{{ names.length === 0 ? ("Aucune lumière aujourd'hui" | translate) : names.length === 1 ? ("1 lumière aujourd'hui" | translate) : ("{{count}} lumières aujourd'hui" | translate: { count: names.length }) }}</strong>
          @if (names.length) {
            <ul>
              @for (name of names; track $index) { <li><i class="bi bi-lightbulb" aria-hidden="true"></i>{{ name }}</li> }
            </ul>
          }
          <small class="text-secondary">{{ 'Une lampe rangée ici plus tard suivra aussi. Les prises et le chauffage ne sont pas touchés.' | translate }}</small>
        </div>
      }
    }
  `,
  host: { class: 'kb-fields' },
})
export class RoomFields {
  readonly aim = model.required<Aim>();
  readonly room = model.required<RoomTarget | null>();
  readonly data = model.required<Values>();
  readonly scene = model<string | null>(null);
  readonly lights = input.required<RoomLight[]>();
  /** Faux : c'est une pièce, et cela ne change pas. */
  readonly choosable = input(true);

  /** Faux : allumer ou éteindre est déjà décidé. */
  readonly turnable = input(true);

  private readonly park = inject(Park);
  private readonly rooms = inject(Rooms);

  protected readonly scenes = inject(Scenes);
  protected readonly lookOf = lookOf;

  protected readonly moods = computed(() => (this.park.places() ?? [])
    .map(({ id, name }) => ({ id, name, scenes: (this.scenes.all() ?? []).filter((one) => one.placeId === id) })).filter((place) => place.scenes.length));
  protected readonly places = computed(() => (this.park.places() ?? []).map((place) => {
    const chip = (room: Room | null): Chip => {
      const target = { placeId: place.id, roomId: room?.id ?? null };
      return { target, name: room?.name ?? t('Toute la maison'), icon: room ? iconOfRoom(room) : 'bi-house', empty: !lightsOf(this.lights(), target).length };
    };
    return { id: place.id, name: place.name, chips: [...this.rooms.in(place.id), null].map(chip) };
  // Un lieu sans lumière n'a rien à proposer, sauf s'il est déjà choisi.
  }).filter((place) => place.id === this.room()?.placeId || place.chips.some((one) => !one.empty)));
  protected readonly on = computed(() => this.data()[lightsOrder]);
  protected readonly now = computed(() => {
    const room = this.room();
    return room && lightsOf(this.lights(), room).map((one) => one.name);
  });

  protected isChosen({ target }: Chip): boolean {
    const room = this.room();
    return room?.placeId === target.placeId && (room.roomId ?? null) === target.roomId;
  }

  protected turn(value: 'on' | 'off'): void {
    this.data.set({ [lightsOrder]: value });
  }
}
