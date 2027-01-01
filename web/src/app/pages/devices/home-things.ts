import { Component, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { Clock } from '../../core/clock';
import { ago } from '../../core/format';
import { Home, addable } from '../../core/homes';
import { t } from '../../core/translation';
import { SensorActions } from '../sensors/sensor-actions';

/** Les appareils d'un Zigbee2MQTT, sur sa page : ceux de Kiwibi, et ceux qui attendent. */
@Component({
  selector: 'kiwibi-home-things',
  imports: [RouterLink, TranslatePipe],
  template: `
    <section class="card" [attr.aria-label]="'Ses appareils' | translate">
      <div class="card-header kb-head flex-wrap">
        <h2 class="h3 mb-0">{{ 'Ses appareils' | translate }}</h2>
        @if (waiting(); as text) {
          <button type="button" class="btn btn-primary" (click)="actions.admitThings(home())"><i class="bi bi-plus-lg me-1" aria-hidden="true"></i>{{ text }}</button>
        }
      </div>
      @if (rows().length) {
        <ul class="list-unstyled mb-0 kb-things card-body">
          @for (row of rows(); track row.thing.ieee) {
            <li class="kb-openable">
              <span class="kb-kind" [class]="row.thing.kind.color"><i class="bi" [class]="row.thing.kind.icon" aria-hidden="true"></i></span>
              <span class="kb-shrink">
                @if (row.thing.trashed) { <strong class="d-block text-break">{{ row.thing.name }}</strong> }
                @else { <a class="kb-open d-block text-break" [routerLink]="['/devices', row.thing.deviceId]">{{ row.thing.name }}</a> }
                <span class="small text-secondary">{{ row.detail }}</span>
              </span>
            </li>
          }
        </ul>
      } @else {
        <p class="card-body text-secondary mb-0">{{ home().listed ? ("Aucun n'est encore dans Kiwibi." | translate) : ("Sa liste arrivera dès qu'il se connectera." | translate) }}</p>
      }
    </section>
  `,
})
export class HomeThings {
  readonly home = input.required<Home>();

  protected readonly actions = inject(SensorActions);
  private readonly clock = inject(Clock);

  protected readonly waiting = computed(() => {
    const count = addable(this.home()).length;
    return !count ? '' : count === 1 ? t('Ajouter 1 appareil') : t('Ajouter {{count}} appareils', { count });
  });
  protected readonly rows = computed(() => this.home().devices.filter((d) => d.deviceId).map((thing) => ({
    thing,
    detail: thing.trashed ? t('À la corbeille') : thing.gone ? t("N'est plus dans Zigbee2MQTT")
      : thing.lastAt ? t('Dernier message {{ago}}', { ago: ago(thing.lastAt, this.clock.now()) }) : t("Rien reçu pour l'instant"),
  })));
}
