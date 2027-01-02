import { httpResource } from '@angular/common/http';
import { Component, computed, inject } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { latest } from '../../../core/latest';
import { Device } from '../../../core/models';
import { Park } from '../../../core/park';
import { refreshOnChange, reloader } from '../../../core/refresh';
import { Session } from '../../../core/session';
import { t } from '../../../core/translation';
import { DeviceMap } from '../../../shared/device-map';

/** La même carte que « Lieux et carte », sans qu'elle gêne le défilement de l'accueil. */
@Component({
  selector: 'kiwibi-map-widget',
  imports: [DeviceMap, TranslatePipe],
  template: `
    <div class="kb-tile-map" role="group" [attr.aria-label]="'La carte de mes lieux. {{places}}' | translate: { places: spoken() }">
      <kiwibi-device-map gentle [devices]="devices()" />
    </div>
  `,
})
export class MapWidget {
  private readonly park = inject(Park);
  private readonly session = inject(Session);
  private readonly resource = httpResource<Device[]>(() => (this.session.profile() ? '/api/map/devices' : undefined));
  protected readonly devices = latest(this.resource, this.session.profile);
  protected readonly spoken = computed(() => (this.park.places() ?? []).filter((p) => p.position)
    .map((p) => (p.offline ? t('{{name}}, {{count}} hors ligne', { name: p.name, count: p.offline }) : p.name)).join(' ; '));

  constructor() {
    refreshOnChange(reloader(this.resource));
  }
}
