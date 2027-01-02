import { httpResource } from '@angular/common/http';
import { Component, computed, inject, input, signal } from '@angular/core';
import { Router } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { latest } from '../../core/latest';
import { MapBase } from '../../core/map';
import { Device } from '../../core/models';
import { Park } from '../../core/park';
import { refreshOnChange, reloader } from '../../core/refresh';
import { Session } from '../../core/session';
import { t } from '../../core/translation';
import { Band } from '../../shared/band';
import { DeviceMap } from '../../shared/device-map';
import { PlaceViews } from '../places/place-views';

/** Les appareils sur une carte OpenStreetMap, regroupés quand ils sont proches. */
@Component({
  imports: [Band, DeviceMap, PlaceViews, TranslatePipe],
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

  private readonly resource = httpResource<Device[]>(() => (this.session.profile() ? { url: '/api/map/devices' } : undefined));
  protected readonly devices = latest(this.resource, this.session.profile);
  protected readonly failed = computed(() => !!this.resource.error() || this.base.failed() || this.park.failed());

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

  constructor() {
    refreshOnChange(reloader(this.resource));
  }

  protected reload(): void {
    this.base.reload();
    this.park.reload();
    this.resource.reload();
  }

  protected choosePlace(place: string): void {
    void this.router.navigate([], { queryParams: { place: place || null }, replaceUrl: true });
  }
}
