import { HttpClient } from '@angular/common/http';
import { Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { AlertRule } from '../../core/alerts';
import { errorMessage } from '../../core/errors';
import { locale } from '../../core/locale';
import { Park } from '../../core/park';
import { Room, Rooms, iconOfRoom } from '../../core/rooms';
import { Automations, stoppedWithout } from '../../core/scenarios';
import { Toasts } from '../../core/toasts';
import { t } from '../../core/translation';
import { Band } from '../../shared/band';
import { Dialogs } from '../../shared/dialogs';
import { MenuAction, MoreMenu } from '../../shared/more-menu';
import { RoomDialog } from './room-dialog';

/** Les pièces du compte, lieu par lieu : les créer, les renommer, les supprimer. Le super administrateur seulement. */
@Component({
  imports: [Band, MoreMenu, RouterLink, TranslatePipe],
  template: `
    <kiwibi-band [heading]="'Pièces' | translate" />
    <div class="kb-content">
      @if (park.places() && rooms.all()) {
        <div class="d-flex flex-wrap align-items-center justify-content-between gap-3">
          <p class="mb-0">{{ "Les pièces de vos lieux. Chaque appareil se range ensuite dans l'une d'elles." | translate }}</p>
          @if (park.deviceCount()) {
            <a class="btn btn-plain" routerLink="/devices" [queryParams]="{ tab: 'rooms' }"><i class="bi bi-house-gear me-1" aria-hidden="true"></i>{{ 'Ranger mes appareils' | translate }}</a>
          }
        </div>
        @for (one of places(); track one.place.id) {
          <section class="card" [attr.aria-label]="'Pièces de {{name}}' | translate: { name: one.place.name }">
            <div class="card-header kb-head">
              <h2 class="h3 mb-0">{{ one.place.name }}</h2>
              <button type="button" class="btn btn-plain" [attr.aria-label]="'Ajouter une pièce à {{name}}' | translate: { name: one.place.name }" (click)="edit(null, one.place.id)">
                <i class="bi bi-plus-lg me-1" aria-hidden="true"></i>{{ 'Ajouter une pièce' | translate }}
              </button>
            </div>
            <ul class="kb-rows">
              @for (row of one.rooms; track row.room.id) {
                <li class="kb-openable">
                  <span class="kb-kind other"><i class="bi" [class]="row.icon" aria-hidden="true"></i></span>
                  <div class="what">
                    <a class="kb-open text-break" routerLink="/devices" [queryParams]="{ room: row.room.id }">{{ row.room.name }}</a>
                    <div class="small text-secondary">
                      {{ row.room.things === 0 ? ('Rien dedans' | translate) : row.room.things === 1 ? ('1 appareil' | translate) : ('{{count}} appareils' | translate: { count: row.room.things }) }}
                    </div>
                  </div>
                  <kiwibi-more [label]="row.more" [actions]="row.actions" />
                </li>
              } @empty {
                <li class="text-secondary">{{ "Aucune pièce pour l'instant." | translate }}</li>
              }
            </ul>
          </section>
        } @empty {
          <p class="text-secondary mb-0">{{ "Créez d'abord un lieu : une pièce est toujours dans un lieu." | translate }}</p>
        }
      } @else {
        <p class="text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
      }
    </div>
  `,
})
export class RoomsPage {
  private readonly http = inject(HttpClient);
  private readonly toasts = inject(Toasts);
  private readonly dialogs = inject(Dialogs);
  protected readonly park = inject(Park);
  protected readonly rooms = inject(Rooms);

  protected readonly places = computed(() => (this.park.places() ?? []).map((place) => ({
    place, rooms: this.rooms.in(place.id).map((room) => ({
      room, icon: iconOfRoom(room), more: t('Autres actions pour {{name}}', { name: room.name }), actions: this.actionsFor(room),
    })),
  })));

  constructor() {
    // Le nombre d'appareils de chaque pièce a pu changer depuis la dernière lecture.
    this.rooms.reload();
  }

  private actionsFor(room: Room): MenuAction[] {
    const name = room.name;
    return [
      { icon: 'bi-pencil', name: t('Modifier'), label: t('Modifier {{name}}', { name }), run: () => this.edit(room, room.placeId) },
      { icon: 'bi-trash', name: t('Supprimer'), label: t('Supprimer {{name}}', { name }), danger: true, run: () => this.remove(room) },
    ];
  }

  protected edit(room: Room | null, placeId: string): Promise<unknown> {
    return this.dialogs.open(RoomDialog, { room, placeId });
  }

  private async remove(room: Room): Promise<void> {
    // Sans leur liste, on ne confirme pas à l'aveugle : ces automatismes seront suspendus.
    let stopped: string[];
    try {
      const [automations, rules] = await Promise.all([
        firstValueFrom(this.http.get<Automations>('/api/automations')), firstValueFrom(this.http.get<AlertRule[]>('/api/alert-rules')),
      ]);
      stopped = [
        ...stoppedWithout(room.id, automations, (target) => this.rooms.nameOf(target)),
        ...rules.filter((rule) => rule.enabled && rule.roomId === room.id).map((rule) => t('« {{name}} »', { name: rule.name })),
      ];
    } catch (error) {
      this.toasts.failure(errorMessage(error));
      return;
    }
    const gone = room.things
      ? t('« {{name}} » disparaît. Ce qui y est rangé reste dans Kiwibi, sans affectation.', { name: room.name })
      : t('« {{name}} » disparaît.', { name: room.name });
    const names = new Intl.ListFormat(locale()).format(stopped);
    await this.dialogs.confirm(
      t('Supprimer une pièce'),
      !stopped.length ? gone : `${gone} ${stopped.length === 1
        ? t("Un automatisme va s'arrêter : {{names}}. Vous pourrez y choisir une autre pièce.", { names })
        : t("{{count}} automatismes vont s'arrêter : {{names}}. Vous pourrez y choisir une autre pièce.", { count: stopped.length, names })}`,
      t('Supprimer'), () => this.rooms.remove(room));
  }
}
