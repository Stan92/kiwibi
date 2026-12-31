import { httpResource } from '@angular/common/http';
import { Component, computed, inject, input } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { latest } from '../core/latest';
import { Park } from '../core/park';
import { localZone } from '../core/schedules';
import { Session } from '../core/session';
import { SunDay, SunTime, nextNight, nextSunTimes, sunHour, sunMoment } from '../core/sun';
import { Dialogs } from './dialogs';

/** Quand le soleil fera partir une commande, ou quand il fera nuit. Sans position du lieu, propose de la choisir. */
@Component({
  selector: 'kiwibi-sun-note',
  imports: [TranslatePipe],
  template: `
    @if (known(); as here) {
      @if (!here.position) {
        <div class="kb-alert" role="alert">
          <i class="bi bi-geo-alt" aria-hidden="true"></i>
          <span class="flex-grow-1">{{ "Kiwibi ne connaît pas la position du lieu « {{place}} » : il en a besoin pour suivre le soleil." | translate: { place: here.name } }}</span>
          @if (session.canManage()) {
            <button type="button" class="btn btn-plain" (click)="locate()">{{ 'Choisir la position' | translate }}</button>
          }
        </div>
      } @else if (sun()) {
        <div class="kb-sun" role="status">
          <i class="bi" [class]="icon()" aria-hidden="true"></i>
          <span>
            @if (time()) {
              @if (times().length) { {{ 'Prochaines fois : {{times}}.' | translate: { times: times().join(', ') } }} }
              @else { {{ "Aucune fois dans les quatre semaines qui viennent." | translate }} }
            } @else if (night(); as next) {
              {{ 'La prochaine nuit : de {{from}} à {{to}}.' | translate: next }}
            } @else {
              {{ "La nuit ne tombe pas ces jours-ci à cet endroit." | translate }}
            }
            <span class="d-block text-secondary">{{ "L'heure suit le soleil toute l'année, d'après la position du lieu « {{place}} »." | translate: { place: here.name } }}</span>
          </span>
        </div>
      }
    }
  `,
})
export class SunNote {
  readonly place = input.required<string>();
  /** Null : c'est la nuit qui compte. */
  readonly time = input<SunTime | null>(null);
  readonly date = input<string | null>(null);
  readonly days = input('');
  readonly timeZone = input(localZone());

  private readonly park = inject(Park);
  private readonly dialogs = inject(Dialogs);
  protected readonly session = inject(Session);

  protected readonly known = computed(() => this.park.places()?.find((p) => p.id === this.place()));
  /** Un texte, pour ne relire que si la position change, et non à chaque relecture des lieux. */
  private readonly spot = computed(() => JSON.stringify(this.known()?.position ?? null));
  private readonly resource = httpResource<SunDay[]>(() =>
    this.spot() === 'null' ? undefined : { url: `/api/places/${this.place()}/sun`, params: { zone: this.timeZone(), days: 28 } });
  protected readonly sun = latest(this.resource, this.place);
  protected readonly icon = computed(() => (this.time() ? (this.time()!.event === 'rise' ? 'bi-sunrise' : 'bi-sunset') : 'bi-moon-stars'));
  protected readonly times = computed(() => {
    const time = this.time();
    return time ? nextSunTimes(this.sun() ?? [], time, { date: this.date(), days: this.days() }).map((at) => sunMoment().format(at)) : [];
  });
  protected readonly night = computed(() => {
    const next = nextNight(this.sun() ?? []);
    return next && { from: sunHour().format(next.from), to: sunHour().format(next.to) };
  });

  protected async locate(): Promise<void> {
    // Chargée seulement ici : elle apporte la carte.
    const { PlaceDialog } = await import('../pages/places/places');
    if ((await this.dialogs.open(PlaceDialog, { place: this.known()! })).done) this.park.reload();
  }
}
