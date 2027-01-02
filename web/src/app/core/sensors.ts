import { httpResource } from '@angular/common/http';
import { Injectable, computed, inject } from '@angular/core';
import { withUnit } from './catalog';
import { latest } from './latest';
import { locale } from './locale';
import { reloader } from './refresh';
import { Session } from './session';

/** Un capteur du commerce et son accès, qualifié ou non. */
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
  /** En service, il envoie trop aujourd'hui : un message par minute est gardé jusqu'à demain. */
  thinned: boolean;
  /** Permis de la commander. Null : pas un modèle que Kiwibi sait commander. */
  commanded: boolean | null;
  /** C'est un serveur LoRaWAN : ses capteurs arrivent seuls. « full » : il en a déjà 500. */
  relay: boolean;
  /** Le serveur LoRaWAN qui envoie pour lui : il n'a alors pas d'accès à lui. */
  source: string | null;
  /** Son numéro chez ce serveur (DevEUI). */
  serial: string | null;
  /** Il peut envoyer par une adresse qui contient une clé. */
  keyed: boolean;
}

interface SensorDesk {
  /** Cette installation reçoit les capteurs du commerce, et ce compte peut en ajouter. */
  open: boolean;
  host: string;
  port: number;
  /** Son adresse web. Vide : elle ne reçoit qu'en MQTT. */
  url: string;
  sensors: Sensor[];
}

/** Ce qu'il faut recopier dans le capteur. Le mot de passe n'est rendu qu'une fois. */
export interface SensorAccess {
  id: string;
  name: string;
  host: string;
  port: number;
  url: string;
  userName: string;
  password: string;
}

/** Où envoyer par le web. */
export const messagesUrl = (access: SensorAccess): string => `${access.url}/v1/messages`;
/** La valeur de l'en-tête « Authorization », pour un outil qui ne demande pas un nom et un mot de passe. Ils n'ont que des lettres et des chiffres. */
export const basicHeader = (access: SensorAccess): string => `Basic ${btoa(`${access.userName}:${access.password}`)}`;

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

export type StateUse = 'opening' | 'presence' | 'running' | 'alarm' | 'text';

/** Ce que veut dire une valeur, par l'adresse de son message et son chemin dedans. Le serveur vérifie tout. */
export interface ValueRule {
  topic: string;
  path: string;
  /** « moment » : l'heure de la mesure, écrite par le capteur. */
  use: 'ignore' | 'measure' | 'moment' | StateUse;
  measure: string | null;
  name: string | null;
  unit: string | null;
  decimals: number;
  factor: number;
  add: number;
  skip: number | null;
  on: string | null;
  off: string | null;
  code: string | null;
}

export interface SensorValue {
  rule: ValueRule;
  /** Ce qu'elle a valu, la plus récente d'abord. */
  seen: string[];
  trust: 'none' | 'likely' | 'sure';
  why: string | null;
  /** Le capteur est qualifié, mais personne n'a encore parlé de cette valeur. */
  new: boolean;
  missing: boolean;
}

export interface SensorValues {
  name: string;
  model: string | null;
  qualified: boolean;
  binary: boolean;
  /** Le capteur du même modèle dont les réglages sont proposés. */
  like: string | null;
  values: SensorValue[];
  measures: { code: string; name: string; units: string[] }[];
  states: { use: StateUse; name: string }[];
  silent: number | null;
  usual: number;
  /** Combien d'autres du même modèle ont encore exactement les mêmes réglages. */
  twins: number;
}

/** Une valeur lue, comme elle se montrera ensuite. */
export interface Reading {
  name: string;
  value: number | null;
  unit: string | null;
  decimals: number;
  state: string | null;
}

export interface SensorPreview {
  problem: string | null;
  lines: { at: string; items: Reading[] }[];
}

const quantity = (one: Reading): string => withUnit(one.value!.toLocaleString(locale(), { maximumFractionDigits: one.decimals }), one.unit);

/** « Température 21,5 °C · Porte : Ouverte ». */
export const readingText = (items: Reading[]): string => items.map((i) => (i.value === null ? `${i.name} : ${i.state}` : `${i.name} ${quantity(i)}`)).join(' · ');
/** Sans les noms des mesures : « 21,5 °C · 48 % ». Pour une liste, où les lignes se ressemblent. */
export const readingShort = (items: Reading[]): string => items.map((i) => (i.value === null ? `${i.name} : ${i.state}` : quantity(i))).join(' · ');

/** Des capteurs à qualifier qui se ressemblent. */
export interface SensorGroup {
  /** Le nom que leur serveur donne à ce modèle. Null : ils envoient seulement les mêmes valeurs. */
  model: string | null;
  source: string | null;
  ids: string[];
}

/** Un capteur seul, du même modèle qu'un autre déjà qualifié : un geste suffit. */
export interface KnownSensor {
  id: string;
  like: string;
  /** Le serveur à qui l'on peut demander de qualifier seul les prochains. */
  relayId: string | null;
  items: Reading[];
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
  /** Elle reçoit aussi par une adresse web, donc d'un serveur LoRaWAN. */
  readonly web = computed(() => this.open() && !!this.desk()!.url);
  /** La toute première réponse n'est pas encore là : on ne sait pas si cette installation reçoit les capteurs du commerce. */
  readonly asking = computed(() => !this.desk() && this.resource.isLoading());
  readonly reload = reloader(this.resource);
}
