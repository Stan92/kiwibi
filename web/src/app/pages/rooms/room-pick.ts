import { Component, computed, inject, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { Room, Rooms, Thing, iconOfRoom } from '../../core/rooms';
import { Session } from '../../core/session';
import { t } from '../../core/translation';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';
import { RoomName } from './room-name';

/** « Où se trouve … ? » : toucher une pièce range l'appareil et ferme. Le super administrateur peut aussi en ajouter une. */
@Component({
  imports: [DialogFrame, RoomName, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="'Où se trouve « {{name}} » ?' | translate: { name: thing.name }" [bare]="true" [error]="error()" (save)="add()" (cancel)="close()">
      @if (choices().length) {
        <div class="kb-chips mb-2" role="group" [attr.aria-label]="'Pièces' | translate">
          @for (room of choices(); track room.id) {
            <button type="button" class="btn btn-plain" [class.active]="thing.roomId === room.id" [attr.aria-pressed]="thing.roomId === room.id" [disabled]="busy()" (click)="put(room)">
              <i class="bi me-2" [class]="icon(room)" aria-hidden="true"></i>{{ room.name }}@if (thing.roomId === room.id) {<i class="bi bi-check-lg ms-2" aria-hidden="true"></i>}
            </button>
          }
        </div>
      } @else {
        <p class="text-secondary">{{ "Ce lieu n'a pas encore de pièce." | translate }}</p>
      }
      <div class="kb-chips">
        <button type="button" class="btn btn-plain kb-none" [class.active]="!thing.roomId" [attr.aria-pressed]="!thing.roomId" [disabled]="busy()" (click)="put(null)">
          <i class="bi bi-house me-2" aria-hidden="true"></i>{{ 'Sans affectation' | translate }}@if (!thing.roomId) {<i class="bi bi-check-lg ms-2" aria-hidden="true"></i>}
        </button>
      </div>
      @if (session.isSuper()) {
        <section class="kb-new-room" aria-labelledby="new-room">
          <h3 class="h4" id="new-room">{{ "Ajouter une pièce, et l'y ranger" | translate }}</h3>
          <kiwibi-room-name [(name)]="name" [(icon)]="chosen">
            <button type="submit" class="btn btn-primary" [disabled]="busy() || !name().trim()">{{ 'Ajouter' | translate }}</button>
          </kiwibi-room-name>
        </section>
      }
    </kiwibi-dialog>
  `,
})
export class RoomPick extends DialogBase {
  thing!: Thing;
  /** La pièce choisie, et comment la dire. */
  roomId: string | null = null;
  label = '';

  private readonly rooms = inject(Rooms);
  protected readonly session = inject(Session);
  protected readonly icon = iconOfRoom;
  protected readonly choices = computed(() => this.rooms.in(this.thing.placeId));
  protected readonly name = signal('');
  protected readonly chosen = signal<string | null>(null);

  protected put(room: Room | null): Promise<void> {
    return this.run(() => this.store(room));
  }

  protected add(): Promise<void> {
    return this.run(async () => this.store(await this.rooms.save(null, this.thing.placeId, this.name().trim(), this.chosen())));
  }

  private async store(room: Room | null): Promise<void> {
    const roomId = room?.id ?? null;
    if (this.thing.roomId !== roomId) await this.rooms.put(this.thing.deviceId, this.thing.element, roomId);
    this.roomId = roomId;
    this.label = room?.name ?? t('Sans affectation');
  }
}
