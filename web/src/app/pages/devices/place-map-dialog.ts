import { Component, DestroyRef, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { LeafletDirective, LeafletLayersDirective } from '@bluehalo/ngx-leaflet';
import { TranslatePipe } from '@ngx-translate/core';
import type * as L from 'leaflet';
import { MapBase, pin, toLatLng } from '../../core/map';
import { Device, Position } from '../../core/models';
import { mark } from '../../core/translation';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';

/** Où est cet appareil : une petite carte, ouverte en touchant son lieu. */
@Component({
  imports: [DialogFrame, LeafletDirective, LeafletLayersDirective, RouterLink, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="place" [bare]="true" (cancel)="close()">
      @if (!position) {
        <p class="mb-3">{{ "Ni cet appareil ni son lieu n'ont encore de position." | translate }}</p>
      } @else {
        @if (base.settings()) {
          <div
            class="kb-map small" role="group" [attr.aria-label]="'Carte' | translate" leaflet [leafletOptions]="options()!"
            [leafletLayers]="layers()" (leafletMapReady)="base.prepare($event, destroyed)"
          ></div>
        } @else if (base.failed()) {
          <p class="text-secondary mb-0">{{ "Le fond de carte n'a pas pu être lu." | translate }}</p>
        }
        <p class="small text-secondary my-2">{{ (device.position ? own : shared) | translate }}</p>
      }
      <div class="d-flex flex-wrap gap-2">
        @if (position) {
          <a class="btn btn-plain" routerLink="/map" [queryParams]="{ device: device.id }" (click)="close()"><i class="bi bi-map me-2" aria-hidden="true"></i>{{ 'Ouvrir la grande carte' | translate }}</a>
        }
        @if (canMove) {
          <button type="button" class="btn btn-plain" (click)="move()"><i class="bi bi-geo-alt me-2" aria-hidden="true"></i>{{ (position ? moveText : placeText) | translate }}</button>
        }
      </div>
    </kiwibi-dialog>
  `,
})
export class PlaceMapDialog extends DialogBase {
  device!: Device;
  /** « Entrée, Maison ». */
  place!: string;
  /** Celle de l'appareil, à défaut celle de son lieu. */
  position: Position | null = null;
  canMove = false;
  /** La personne veut le déplacer : à qui a ouvert cette fenêtre d'ouvrir l'autre. */
  moving = false;

  protected readonly base = inject(MapBase);
  protected readonly destroyed = inject(DestroyRef);
  protected readonly own = mark('Cet appareil a sa propre position.');
  protected readonly shared = mark('La position de son lieu : cet appareil n\'en a pas à lui.');
  protected readonly moveText = mark('Déplacer');
  protected readonly placeText = mark('Placer sur la carte');

  protected readonly options = computed((): L.MapOptions | null =>
    (this.base.settings() ? this.base.options({ center: toLatLng(this.position!), zoom: 16 }) : null));
  protected readonly layers = computed(() => [pin(this.position!, this.device.kind, this.device.name, !this.device.online, { interactive: false })]);

  protected move(): void {
    this.moving = true;
    this.close();
  }
}
