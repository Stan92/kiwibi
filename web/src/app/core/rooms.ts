import { HttpClient, httpResource } from '@angular/common/http';
import { Injectable, computed, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { latest } from './latest';
import { DeviceKind } from './models';
import { Park } from './park';
import { Session } from './session';
import { mark } from './translation';

/** Une pièce d'un lieu : elle range, sans rien permettre ni interdire. */
export interface Room {
  id: string;
  placeId: string;
  name: string;
  /** Une clé de « roomIcons ». */
  icon: string;
  /** Combien d'appareils et d'objets derrière une carte y sont rangés. */
  things: number;
}

/** Quelque chose à ranger : un appareil, ou un objet derrière lui (« element »), porté par la carte « holder ». */
export interface Thing {
  deviceId: string;
  element: string | null;
  name: string;
  holder: string | null;
  kind: DeviceKind;
  placeId: string;
  /** La pièce choisie. Null : sans affectation, même si la carte d'un objet en a une. */
  roomId: string | null;
  /** L'appareil ne s'est jamais connecté : sans doute un essai abandonné. */
  neverSeen: boolean;
}

/** Les lumières d'une pièce, ou de tout un lieu (« roomId » null) : ce qu'un automatisme allume ou éteint. */
export interface RoomTarget {
  placeId: string;
  roomId: string | null;
}

/** Une lumière d'aujourd'hui, et où elle est rangée. */
export interface RoomLight extends RoomTarget {
  /** L'appareil, ou la carte qui la porte. */
  deviceId: string;
  name: string;
}

export const lightsOf = (all: RoomLight[], { placeId, roomId }: RoomTarget): RoomLight[] =>
  all.filter((one) => one.placeId === placeId && (!roomId || one.roomId === roomId));

/** Les icônes d'une pièce ; mêmes codes que le serveur (RoomIcons). Le nom est une clé, à traduire. */
export const roomIcons: Record<string, { icon: string; name: string }> = {
  living: { icon: 'bi-lamp', name: mark('Salon') },
  kitchen: { icon: 'bi-cup-hot', name: mark('Cuisine') },
  dining: { icon: 'bi-fork-knife', name: mark('Salle à manger') },
  bedroom: { icon: 'bi-moon-stars', name: mark('Chambre') },
  kids: { icon: 'bi-balloon', name: mark("Chambre d'enfant") },
  bathroom: { icon: 'bi-droplet', name: mark('Salle de bain') },
  toilet: { icon: 'bi-badge-wc', name: mark('Toilettes') },
  entrance: { icon: 'bi-door-open', name: mark('Entrée') },
  office: { icon: 'bi-briefcase', name: mark('Bureau') },
  laundry: { icon: 'bi-basket', name: mark('Buanderie') },
  garage: { icon: 'bi-car-front', name: mark('Garage') },
  basement: { icon: 'bi-box-seam', name: mark('Cave') },
  attic: { icon: 'bi-archive', name: mark('Grenier') },
  garden: { icon: 'bi-tree', name: mark('Jardin') },
  terrace: { icon: 'bi-sun', name: mark('Terrasse') },
  other: { icon: 'bi-house', name: mark('Autre pièce') },
};

export const iconOfRoom = (room: Room): string => (roomIcons[room.icon] ?? roomIcons['other']).icon;

/** Les pièces de tous les lieux visibles, par nom. */
@Injectable({ providedIn: 'root' })
export class Rooms {
  private readonly http = inject(HttpClient);
  private readonly session = inject(Session);
  private readonly park = inject(Park);

  private readonly resource = httpResource<Room[]>(() => (this.session.profile() ? { url: '/api/rooms' } : undefined));
  /** Null tant que rien n'est arrivé. */
  readonly all = latest(this.resource, this.session.profile);
  readonly failed = computed(() => !!this.resource.error());
  private readonly byId = computed(() => new Map(this.all()?.map((r) => [r.id, r])));

  find(id: string | null | undefined): Room | null {
    return (id && this.byId().get(id)) || null;
  }

  in(placeId: string | null | undefined): Room[] {
    return (this.all() ?? []).filter((r) => r.placeId === placeId);
  }

  /** « Salon », ou le nom du lieu entier. Undefined si l'un ou l'autre n'existe plus. */
  nameOf({ placeId, roomId }: RoomTarget): string | undefined {
    return (roomId ? this.find(roomId)?.name : this.park.placeName(placeId)) || undefined;
  }

  /** « Salon, Maison », ou le lieu seul. */
  where(thing: { placeId: string; roomId?: string | null }): string {
    const [room, place] = [this.find(thing.roomId), this.park.placeName(thing.placeId)];
    return room ? `${room.name}, ${place}` : place;
  }

  /** Range un appareil, ou un objet derrière lui. Null : sans affectation. */
  async put(deviceId: string, element: string | null, roomId: string | null): Promise<void> {
    await firstValueFrom(this.http.put(`/api/devices/${encodeURIComponent(deviceId)}/room`, { roomId, element }));
    this.reload();
  }

  /** Crée une pièce, ou change celle-ci. Rend la pièce créée. */
  async save(room: Room | null, placeId: string, name: string, icon: string | null): Promise<Room> {
    const saved = await firstValueFrom(room
      ? this.http.put<null>(`/api/rooms/${room.id}`, { placeId, name, icon })
      : this.http.post<Room>('/api/rooms', { placeId, name, icon }));
    this.reload();
    return saved ?? { ...room!, name };
  }

  async remove(room: Room): Promise<void> {
    await firstValueFrom(this.http.delete(`/api/rooms/${room.id}`));
    this.reload();
  }

  reload(): void {
    this.resource.reload();
  }
}
