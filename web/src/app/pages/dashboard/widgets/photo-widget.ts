import { Component, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { Clock } from '../../../core/clock';
import { ago } from '../../../core/format';
import { HomeDevice } from '../../../core/home';
import { PhotoImage } from '../../devices/photo-image';

/** La dernière photo d'une caméra. La toucher ouvre ses photos. */
@Component({
  selector: 'kiwibi-photo-widget',
  imports: [PhotoImage, RouterLink, TranslatePipe],
  template: `
    <a class="kb-tile-photo" [routerLink]="['/devices', device().id]" [queryParams]="{ tab: 'photos' }">
      <span class="kb-tile-title">{{ device().name }}@if (age()) { · {{ age() }} }</span>
      @if (device().photoId; as photo) {
        <kiwibi-photo [photo]="photo" [description]="'Dernière photo de {{name}}' | translate: { name: device().name }" />
      } @else {
        <small>{{ 'Aucune photo pour le moment.' | translate }}</small>
      }
    </a>
  `,
})
export class PhotoWidget {
  readonly device = input.required<HomeDevice>();
  private readonly clock = inject(Clock);
  protected readonly age = computed(() => (this.device().photoAt ? ago(this.device().photoAt!, this.clock.now()) : ''));
}
