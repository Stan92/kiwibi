import { Component, OnInit, inject, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { Room, Rooms } from '../../core/rooms';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';
import { RoomName } from './room-name';

/** Ajouter ou modifier une pièce. */
@Component({
  imports: [DialogFrame, RoomName, TranslatePipe],
  template: `
    <kiwibi-dialog
      [heading]="room ? ('Modifier une pièce' | translate) : ('Ajouter une pièce' | translate)" [label]="room ? ('Enregistrer' | translate) : ('Ajouter' | translate)"
      [busy]="busy()" [error]="error()" (save)="save()" (cancel)="close()"
    >
      <kiwibi-room-name [(name)]="name" [(icon)]="icon" />
    </kiwibi-dialog>
  `,
})
export class RoomDialog extends DialogBase implements OnInit {
  room: Room | null = null;
  placeId = '';

  private readonly rooms = inject(Rooms);
  protected readonly name = signal('');
  protected readonly icon = signal<string | null>(null);

  ngOnInit(): void {
    this.name.set(this.room?.name ?? '');
    this.icon.set(this.room?.icon ?? null);
  }

  protected save(): Promise<void> {
    return this.run(() => this.rooms.save(this.room, this.placeId, this.name().trim(), this.icon()));
  }
}
