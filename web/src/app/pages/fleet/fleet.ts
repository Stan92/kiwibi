import { httpResource } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { Clock } from '../../core/clock';
import { Fleet, fleetStates, reasonText } from '../../core/fleet';
import { latest } from '../../core/latest';
import { Park } from '../../core/park';
import { refreshOnChange } from '../../core/refresh';
import { t } from '../../core/translation';
import { Band } from '../../shared/band';

/** L'état du parc : les cartes qui vont mal, sur les 7 derniers jours, chacun pour ses lieux. */
@Component({
  imports: [Band, FormsModule, RouterLink, TranslatePipe],
  template: `
    <kiwibi-band [heading]="'État du parc' | translate" />
    <div class="kb-content">
      @if (resource.error()) {
        <div class="kb-alert" role="alert">
          <i class="bi bi-exclamation-triangle" aria-hidden="true"></i>
          <span class="flex-grow-1">{{ "L'état du parc n'a pas pu être lu." | translate }}</span>
          <button type="button" class="btn btn-plain" (click)="resource.reload()">{{ 'Réessayer' | translate }}</button>
        </div>
      }
      @if (fleet(); as f) {
        <section class="card mb-4" aria-labelledby="fleet-title">
          <div class="card-header kb-head">
            <h2 class="h3 mb-0" id="fleet-title">{{ 'Cartes à regarder' | translate }}</h2>
            @if ((park.places()?.length ?? 0) > 1) {
              <select class="form-select w-auto" [attr.aria-label]="'Lieu' | translate" [ngModel]="place()" (ngModelChange)="place.set($event)">
                <option value="">{{ 'Tous les lieux' | translate }}</option>
                @for (p of park.places(); track p.id) { <option [value]="p.id">{{ p.name }}</option> }
              </select>
            }
          </div>
          <p class="card-body pt-0 mb-0 small text-secondary">{{ rule() }}</p>
          @if (rows().length) {
            <ul class="list-unstyled mb-0">
              @for (row of rows(); track row.id) {
                <li class="card-body border-top d-flex flex-wrap align-items-start gap-2">
                  <div class="flex-grow-1 min-w-0">
                    <a class="fw-semibold" [routerLink]="['/devices', row.id]">{{ row.name }}</a>
                    <span class="text-secondary"> · {{ row.place }}</span>
                    <ul class="small mb-0 ps-3">
                      @for (reason of row.reasons; track reason) { <li>{{ reason }}</li> }
                    </ul>
                  </div>
                  <span class="kb-health" [class]="row.state">{{ row.stateName }}</span>
                </li>
              }
            </ul>
          } @else {
            <p class="card-body pt-0 mb-0">{{ 'Aucune carte à regarder : tout va bien.' | translate }}</p>
          }
        </section>
        @if (good().length) {
          <details class="card">
            <summary class="card-body">{{ goodLabel() }}</summary>
            <ul class="list-unstyled card-body pt-0 mb-0">
              @for (row of good(); track row.id) {
                <li class="py-1"><a [routerLink]="['/devices', row.id]">{{ row.name }}</a><span class="text-secondary"> · {{ row.place }}</span></li>
              }
            </ul>
          </details>
        }
      } @else if (resource.isLoading()) {
        <p class="text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
      }
    </div>
  `,
})
export class FleetPage {
  private readonly clock = inject(Clock);
  protected readonly park = inject(Park);
  protected readonly place = signal('');
  protected readonly resource = httpResource<Fleet>(() => '/api/fleet');
  protected readonly fleet = latest(this.resource);

  private readonly shown = computed(() =>
    (this.fleet()?.devices ?? []).filter((d) => !this.place() || d.placeId === this.place()),
  );
  protected readonly rows = computed(() => {
    const fleet = this.fleet();
    if (!fleet) return [];
    const now = this.clock.now();
    return this.shown().filter((d) => d.state !== 'good').map((d) => ({
      id: d.id,
      name: d.name,
      place: this.park.placeName(d.placeId),
      state: d.state,
      stateName: t(fleetStates[d.state]),
      reasons: d.reasons.map((r) => reasonText(d, r, fleet, now)),
    }));
  });
  protected readonly good = computed(() =>
    this.shown().filter((d) => d.state === 'good').map((d) => ({ id: d.id, name: d.name, place: this.park.placeName(d.placeId) })),
  );
  protected readonly goodLabel = computed(() => this.good().length > 1
    ? t('{{count}} cartes en bon état', { count: this.good().length })
    : this.good().length ? t('{{count}} carte en bon état', { count: this.good().length }) : t('Aucune carte en bon état'));
  protected readonly rule = computed(() => {
    const l = this.fleet()?.thresholds;
    return l
      ? t(
          'Sur les 7 derniers jours. À surveiller : {{day}} coupures en 24 h ou {{week}} en 7 jours, moins de {{percent}} % du temps en ligne, {{crashes}} plantages, Wi-Fi sous {{wifi}} dBm, programme ou SDK plus ancien. Problème : hors ligne depuis {{hours}} h, batterie sous {{battery}} %.',
          {
            day: l.cutsPerDay, week: l.cutsPerWeek, percent: l.onlinePercent, crashes: l.crashesPerWeek, wifi: l.weakWifiDbm,
            hours: l.absentHours, battery: l.batteryPercent,
          },
        )
      : '';
  });

  constructor() {
    refreshOnChange(() => this.resource.reload());
  }
}
