import { httpResource } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { latest } from './latest';
import { DeviceKind } from './models';
import { reloader } from './refresh';
import { Room } from './rooms';
import { Session } from './session';
import { readChoice, saveChoice } from './storage';

/** Un appareil de la liste d'un Zigbee2MQTT. */
export interface ZigbeeThing {
  /** Son adresse Zigbee : son identité. */
  ieee: string;
  name: string;
  vendor: string | null;
  model: string | null;
  kind: DeviceKind;
  /** « unsupported » : Zigbee2MQTT ne le connaît pas ; « refused » : serrure ou alarme ; « unknown » : rien que Kiwibi sache lire. */
  limit: 'none' | 'unsupported' | 'refused' | 'unknown';
  /** Son appareil dans Kiwibi. Null : pas encore ajouté. */
  deviceId: string | null;
  trashed: boolean;
  /** Il n'est plus dans Zigbee2MQTT. */
  gone: boolean;
  lastAt: string | null;
}

/** Un Zigbee2MQTT relié : son identifiant est aussi celui de l'appareil qui le représente. */
export interface Home {
  id: string;
  name: string;
  placeId: string;
  userName: string;
  online: boolean;
  suspended: boolean;
  /** Sa liste d'appareils est arrivée : la liaison marche. */
  listed: boolean;
  lastMessageAt: string | null;
  devices: ZigbeeThing[];
}

/** Ce qui peut encore entrer dans Kiwibi. */
export const addable = (home: Home): ZigbeeThing[] => home.devices.filter((d) => d.limit === 'none' && !d.deviceId && !d.gone);

/** Les mots d'un nom, sans accent ni majuscule : « Porte_Entrée » donne « porte entree ». */
const words = (text: string) => (text.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase().match(/[\p{L}\p{N}]+/gu) ?? []).join(' ');

/** La pièce dont le nom est dans celui de l'appareil : « salon/lampe » va dans le salon. Le nom le plus long l'emporte. */
export const guessRoom = (name: string, rooms: Room[]): string =>
  rooms.filter((room) => words(room.name) && ` ${words(name)} `.includes(` ${words(room.name)} `))
    .sort((a, b) => b.name.length - a.name.length)[0]?.id ?? '';

const key = 'zigbee-seen';

/** Les Zigbee2MQTT des lieux que gère la personne ; rien pour les autres. */
@Injectable({ providedIn: 'root' })
export class Homes {
  private readonly session = inject(Session);
  private readonly resource = httpResource<Home[]>(() =>
    this.session.profile() && this.session.canManage() && this.session.member() ? { url: '/api/homes' } : undefined);

  /** Null tant que rien n'est arrivé. */
  readonly all = latest(this.resource, this.session.profile);
  readonly reload = reloader(this.resource);

  /** Ceux que la personne a déjà vus sans les ajouter : ne plus les lui annoncer. Gardé dans ce navigateur. */
  private readonly seen = signal<ReadonlySet<string>>(new Set(readChoice(key)?.split(' ').filter(Boolean)));
  /** Ceux qui ont de nouveaux appareils à proposer. */
  readonly news = computed(() => (this.all() ?? [])
    .map((home) => ({ home, things: addable(home).filter((d) => !this.seen().has(d.ieee)) })).filter((one) => one.things.length));

  see(home: Home): void {
    this.seen.update((seen) => new Set([...seen, ...home.devices.map((d) => d.ieee)]));
    saveChoice(key, [...this.seen()].join(' '));
  }

  /** La maison de cet appareil, et ce qu'il y est. « thing » est vide pour Zigbee2MQTT lui-même. */
  of(deviceId: string): { home: Home; thing: ZigbeeThing | null } | null {
    for (const home of this.all() ?? []) {
      const thing = home.devices.find((d) => d.deviceId === deviceId) ?? null;
      if (thing || home.id === deviceId) return { home, thing };
    }
    return null;
  }
}
