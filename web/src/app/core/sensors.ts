import { httpResource } from '@angular/common/http';
import { Injectable, computed, inject } from '@angular/core';
import { latest } from './latest';
import { reloader } from './refresh';
import { Session } from './session';

/** Un capteur du commerce pas encore qualifié : il envoie des messages que Kiwibi ne sait pas encore lire. */
export interface Sensor {
  id: string;
  name: string;
  placeId: string;
  userName: string;
  suspended: boolean;
  createdAt: string;
  lastMessageAt: string | null;
  /** Reçus depuis le début, sans les exemples collés. */
  messages: number;
  examples: number;
  /** Jamais entendu, plus de 30 jours après sa création. */
  unused: boolean;
  /** Ses messages du jour ont rempli sa place : les suivants ne sont pas gardés avant demain. */
  full: boolean;
}

interface SensorDesk {
  /** Cette installation reçoit les capteurs du commerce, et ce compte peut en ajouter. */
  open: boolean;
  host: string;
  port: number;
  sensors: Sensor[];
}

/** Ce qu'il faut recopier dans le capteur. Le mot de passe n'est rendu qu'une fois. */
export interface SensorAccess {
  id: string;
  name: string;
  host: string;
  port: number;
  userName: string;
  password: string;
}

export interface SensorMessage {
  id: string;
  at: string;
  topic: string;
  /** Le nom que le capteur se donne : une indication. */
  client: string;
  form: 'json' | 'text' | 'binary';
  text: string;
  /** Un exemple collé à l'écran. */
  pasted: boolean;
}

/** Les capteurs à qualifier des lieux que gère la personne ; rien pour les autres. */
@Injectable({ providedIn: 'root' })
export class Sensors {
  private readonly session = inject(Session);
  private readonly resource = httpResource<SensorDesk>(() =>
    this.session.profile() && this.session.canManage() && this.session.member() ? { url: '/api/sensors' } : undefined);
  private readonly desk = latest(this.resource, this.session.profile);

  /** Null tant que rien n'est arrivé. */
  readonly all = computed(() => this.desk()?.sensors ?? null);
  readonly open = computed(() => !!this.desk()?.open);
  readonly reload = reloader(this.resource);

  find(id: string): Sensor | undefined {
    return this.all()?.find((s) => s.id === id);
  }
}
