import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { Park } from '../../core/park';
import { Rooms } from '../../core/rooms';
import { Session } from '../../core/session';

const later = 'kiwibi.arrange-later';

/** Une seule invitation à ranger par pièce, à qui peut en créer : seulement s'il y a de quoi, et tant qu'on ne l'a pas remise à plus tard. */
@Component({
  selector: 'kiwibi-arrange-invite',
  imports: [RouterLink, TranslatePipe],
  template: `
    @if (inviting()) {
      <div class="kb-arrange">
        <i class="bi bi-house-gear" aria-hidden="true"></i>
        <span>{{ 'Rangez vos appareils par pièce : cette page vous les montrera pièce par pièce.' | translate }}</span>
        <div class="d-flex gap-2">
          <a class="btn btn-plain btn-sm" routerLink="/devices" [queryParams]="{ tab: 'rooms' }">{{ 'Ranger' | translate }}</a>
          <button type="button" class="btn btn-link btn-sm" (click)="notNow()">{{ 'Plus tard' | translate }}</button>
        </div>
      </div>
    }
  `,
})
export class ArrangeInvite {
  private readonly park = inject(Park);
  private readonly rooms = inject(Rooms);
  private readonly session = inject(Session);
  private readonly postponed = signal(localStorage.getItem(later) !== null);
  protected readonly inviting = computed(() => !this.postponed() && this.session.isSuper() && this.rooms.all()?.length === 0 && (this.park.deviceCount() ?? 0) > 1);

  protected notNow(): void {
    localStorage.setItem(later, '1');
    this.postponed.set(true);
  }
}
