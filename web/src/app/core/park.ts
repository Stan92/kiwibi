import { httpResource } from '@angular/common/http';
import { Injectable, computed, effect, inject, untracked } from '@angular/core';
import { latest } from './latest';
import { Live } from './live';
import { Device, Place, Position } from './models';
import { Session } from './session';

/** Les lieux de l'utilisateur, avec le nombre de leurs appareils. Relus dès que le serveur annonce un changement. */
@Injectable({ providedIn: 'root' })
export class Park {
  private readonly session = inject(Session);
  private readonly live = inject(Live);

  // Un objet neuf à chaque connexion : un autre utilisateur relit tout.
  private readonly resource = httpResource<Place[]>(() =>
    this.session.profile() ? { url: '/api/places' } : undefined,
  );
  /** Null tant que rien n'est arrivé. */
  readonly places = latest(this.resource, this.session.profile);
  readonly failed = computed(() => !!this.resource.error());
  readonly deviceCount = computed(() => this.places()?.reduce((sum, p) => sum + p.devices, 0));

  private readonly byId = computed(() => new Map(this.places()?.map((p) => [p.id, p])));

  constructor() {
    effect(() => {
      if (this.live.changes() > 0) untracked(() => this.reload());
    });
  }

  placeName(id: string): string {
    return this.byId().get(id)?.name ?? '';
  }

  /** La position d'un appareil, à défaut celle de son lieu. */
  positionOf(device: Pick<Device, 'position' | 'placeId'>): Position | null {
    return device.position ?? this.byId().get(device.placeId)?.position ?? null;
  }

  reload(): void {
    this.resource.reload();
  }
}
