import { Component, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { Clock } from '../../core/clock';
import { Fault, faultIcon, faultName, lasted, nameOf } from '../../core/faults';
import { dateTime, time } from '../../core/format';
import { t } from '../../core/translation';

/** Des pannes : qui, quoi, pourquoi, combien de temps ; et pour celles qui durent, quoi faire. */
@Component({
  selector: 'kiwibi-fault-list',
  imports: [RouterLink, TranslatePipe],
  template: `
    <ul class="kb-events kb-faults">
      @for (row of rows(); track row.fault.id) {
        <li>
          <i class="bi" [class]="row.icon" [class.alert-icon]="!row.fault.endedAt" aria-hidden="true"></i>
          <div class="kb-shrink">
            @if (named()) {
              @if (row.fault.devices.length === 1) {
                <a class="kb-name text-break" [routerLink]="['/devices', row.fault.devices[0].deviceId]">{{ row.name }}</a>
              } @else {
                <span class="kb-name">{{ row.name }}</span>
              }
            }
            <div class="text-break">{{ row.what }}</div>
            @if (row.fault.why || row.again) { <div class="small text-secondary">{{ row.fault.why }}@if (row.fault.why && row.again) { · }{{ row.again }}</div> }
            @if (named()) { <div class="small text-secondary"><i class="bi bi-geo-alt" aria-hidden="true"></i> {{ row.fault.devices[0].placeName }}</div> }
            @if (row.fault.devices.length > 1) {
              <details class="small mt-1">
                <summary>{{ 'Voir les appareils' | translate }}</summary>
                <ul class="kb-fallen">
                  @for (one of row.fault.devices; track $index) {
                    <li><a [routerLink]="['/devices', one.deviceId]">{{ nameOf(one) }}</a>@if (one.endedAt) { <span class="text-secondary"> · {{ lasted(one.since, one.endedAt) }}</span> }</li>
                  }
                </ul>
              </details>
            }
          </div>
          <div class="kb-event-end small text-secondary">
            <time [attr.datetime]="row.fault.since">{{ row.at }}</time>
            @if (row.long) { <span>{{ row.long }}</span> }
          </div>
          @if (row.fault.steps.length) {
            <ul class="kb-fault-steps small" [attr.aria-label]="'Quoi faire' | translate">
              @for (step of row.fault.steps; track $index) { <li><i class="bi bi-arrow-right" aria-hidden="true"></i>{{ step }}</li> }
            </ul>
          }
        </li>
      }
    </ul>
  `,
})
export class FaultList {
  private readonly clock = inject(Clock);
  readonly faults = input.required<Fault[]>();
  /** Montre l'appareil et son lieu. */
  readonly named = input(true);
  /** Le jour est déjà dit au-dessus. */
  readonly timeOnly = input(false);

  protected readonly nameOf = nameOf;
  protected readonly lasted = lasted;
  protected readonly rows = computed(() => this.faults().map((fault) => ({
    fault, again: fault.times > 1 ? t('{{count}}e fois en 7 jours', { count: fault.times }) : '', name: faultName(fault), icon: faultIcon(fault.kind), what: fault.devices[0].what,
    at: this.timeOnly() ? time(fault.since) : dateTime(fault.since),
    long: fault.instant ? null : fault.endedAt ? lasted(fault.since, fault.endedAt) : t('depuis {{duration}}', { duration: lasted(fault.since, this.clock.now()) }),
  })));
}
