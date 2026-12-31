import { Component, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { Clock } from '../../core/clock';
import { Fleet, reasonText, restartReasons, wifiText } from '../../core/fleet';
import { ago } from '../../core/format';
import { t } from '../../core/translation';

/** L'état d'une carte sur 7 jours, dans la rubrique « Mesures » de sa fiche. */
@Component({
  selector: 'kiwibi-device-health',
  imports: [RouterLink, TranslatePipe],
  template: `
    @if (view(); as v) {
      <section class="card mt-3" [attr.aria-label]="'État' | translate">
        <div class="card-header kb-head">
          <h2 class="h3 mb-0">{{ 'État' | translate }}</h2>
          <a routerLink="/fleet" class="small">{{ 'État du parc' | translate }}</a>
        </div>
        <div class="card-body pt-0">
          <dl class="row mb-0">
            <dt class="col-sm-4 fw-normal text-secondary">{{ 'Coupures' | translate }}</dt><dd class="col-sm-8 mb-1">{{ v.cuts }}</dd>
            <dt class="col-sm-4 fw-normal text-secondary">{{ 'Temps en ligne' | translate }}</dt><dd class="col-sm-8 mb-1">{{ v.share }}</dd>
            @if (v.wifi) {
              <dt class="col-sm-4 fw-normal text-secondary">{{ 'Signal Wi-Fi' | translate }}</dt><dd class="col-sm-8 mb-1">{{ v.wifi }}</dd>
            }
            @if (v.started) {
              <dt class="col-sm-4 fw-normal text-secondary">{{ 'Dernier démarrage' | translate }}</dt><dd class="col-sm-8 mb-1">{{ v.started }}</dd>
            }
          </dl>
          @if (v.reasons.length) {
            <ul class="small mt-2 mb-0 ps-3">
              @for (reason of v.reasons; track reason) { <li>{{ reason }}</li> }
            </ul>
          }
        </div>
      </section>
    }
  `,
})
export class DeviceHealth {
  private readonly clock = inject(Clock);
  readonly fleet = input<Fleet | null | undefined>();

  protected readonly view = computed(() => {
    const fleet = this.fleet();
    const device = fleet?.devices[0];
    if (!fleet || !device) return null;
    return {
      cuts: t('{{day}} depuis hier, {{week}} en 7 jours', { day: device.cutsDay, week: device.cutsWeek }),
      share: device.onlineShare === null ? t("pas encore calculé (moins d'un jour)") : `${Math.floor(device.onlineShare * 100)} %`,
      wifi: device.wifi === null ? null : wifiText(device.wifi),
      started: this.started(device.startedAt, device.lastRestart),
      reasons: device.reasons.map((r) => reasonText(device, r, fleet, this.clock.now())),
    };
  });

  /** « il y a 2 h, plantage » : ce que la carte a dit de son dernier démarrage, s'il y en a un. */
  private started(at: string | null, reason: string | null): string | null {
    const why = reason === null ? null : t(restartReasons[reason] ?? restartReasons['unknown']);
    if (at === null) return why;
    const when = ago(at, this.clock.now());
    return why ? `${when}, ${why}` : when;
  }
}
