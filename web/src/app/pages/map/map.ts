import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, input, signal } from '@angular/core';
import { Router } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { MapBase } from '../../core/map';
import { MapDevices } from '../../core/map-devices';
import { Device } from '../../core/models';
import { Park } from '../../core/park';
import { Session } from '../../core/session';
import { t } from '../../core/translation';
import { Band } from '../../shared/band';
import { DeviceMap } from '../../shared/device-map';
import { DeviceActions } from '../devices/device-actions';
import { PlaceViews } from '../places/place-views';

/** Les appareils sur une carte OpenStreetMap, regroupés quand ils sont proches. */
@Component({
  imports: [Band, DeviceMap, PlaceViews, TranslatePipe],
  providers: [MapDevices],
  templateUrl: './map.html',
})
export class MapPage {
  /** Dans l'adresse : un lieu à montrer seul, ou un appareil sur lequel s'ouvrir. */
  readonly place = input<string>();
  readonly device = input<string>();

  protected readonly base = inject(MapBase);
  private readonly router = inject(Router);
  protected readonly park = inject(Park);
  protected readonly session = inject(Session);

  private readonly actions = inject(DeviceActions);
  private readonly http = inject(HttpClient);
  private readonly source = inject(MapDevices);
  protected readonly devices = this.source.all;
  protected readonly failed = computed(() => this.source.failed() || this.base.failed() || this.park.failed());

  protected readonly state = signal<'all' | 'online' | 'offline'>('all');
  private readonly inPlace = computed(() => (this.devices() ?? []).filter((d) => !this.place() || d.placeId === this.place()));
  protected readonly states = computed(() => {
    const online = this.inPlace().filter((d) => d.online).length;
    return [
      { value: 'all' as const, name: t('Tous'), count: this.inPlace().length },
      { value: 'online' as const, name: t('En ligne'), count: online },
      { value: 'offline' as const, name: t('Hors ligne'), count: this.inPlace().length - online },
    ];
  });
  protected readonly shown = computed(() =>
    this.inPlace().filter((d) => this.state() === 'all' || d.online === (this.state() === 'online')),
  );
  protected readonly unplaced = computed(() => this.shown().filter((d) => !this.park.positionOf(d)).length);

  protected reload(): void {
    this.base.reload();
    this.park.reload();
    this.source.reload();
  }

  /** Donne une position à un appareil qui n'en a pas. */
  protected async put(id: string): Promise<void> {
    const device = await firstValueFrom(this.http.get<Device>(`/api/devices/${encodeURIComponent(id)}`)).catch(() => null);
    if (device && (await this.actions.edit(device))) this.source.reload();
  }

  protected choosePlace(place: string): void {
    void this.router.navigate([], { queryParams: { place: place || null }, replaceUrl: true });
  }
}
