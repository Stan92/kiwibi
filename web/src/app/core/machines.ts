import { httpResource } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { withUnit } from './catalog';
import { latest } from './latest';
import { locale } from './locale';
import { reloader } from './refresh';
import { StateUse, ValueRule } from './sensors';
import { Session } from './session';
import { t } from './translation';

/** Un endroit où le boîtier peut joindre des machines : un adaptateur, ou une adresse du réseau local. */
export interface MachineLine {
  id: string;
  wired: boolean;
}

/** Un petit ordinateur qui lit des machines. */
export interface MachineBox {
  id: string;
  name: string;
  placeId: string;
  online: boolean;
  lines: MachineLine[];
}

/** Comment joindre une machine. */
export interface MachineWay {
  boxId: string;
  line: string;
  unit: number;
  speed: number;
  parity: string;
  stopBits: number;
}

export type Area = 'input' | 'holding' | 'coil' | 'discrete';

/** Une case qui a répondu. */
export interface MachineCell {
  area: Area;
  address: number;
  word: number;
  /** Ce que ce pourrait être, d'après sa valeur seule. */
  measure: string | null;
}

/** Une façon de lire une case. « spot » est à garder tel quel. */
export interface MachineGuess {
  spot: string;
  area: Area;
  address: number;
  factor: number;
  value: number;
  likely: boolean;
}

export interface MachineWords {
  measures: { code: string; name: string; units: string[] }[];
  states: { use: StateUse; name: string }[];
}

export interface ModelFound {
  id: string;
  vendor: string;
  model: string;
  about: string;
}

/** Bien des modèles commencent déjà par leur marque : « XY-MD02 », de XY. */
export const modelName = ({ vendor, model }: ModelFound): string => (model.toLowerCase().startsWith(vendor.toLowerCase()) ? model : `${vendor} ${model}`);

export interface ModelValue {
  name: string;
  group: string | null;
  rule: ValueRule;
  chosen: boolean;
}

export interface MachineModel {
  name: string;
  unit: number;
  speed: number;
  parity: string;
  stopBits: number;
  values: ModelValue[];
  /** Ce que la fiche dit que l'on peut régler. */
  controls: MachineControl[];
}

export type ControlKind = 'switch' | 'button' | 'number';

/** Ce que l'on peut écrire dans une machine : une seule case, et les seules valeurs qu'elle peut recevoir. */
export interface MachineControl {
  spot: string;
  name: string;
  kind: ControlKind;
  unit: string | null;
  factor: number;
  add: number;
  min: number | null;
  max: number | null;
  /** Ce qu'attend la machine pour « en marche » (ou pour un appui), et pour l'arrêt. */
  on: number;
  off: number;
  automated: boolean;
  assisted: boolean;
  /** Donné par Kiwibi. */
  code: string | null;
}

/** 20 commandes au plus par machine. */
export const MAX_CONTROLS = 20;

/** Une case de la table des contacts ne connaît que 0 et 1 ; les autres peuvent attendre n'importe quel nombre. */
export const isCoil = (spot: string): boolean => spot.startsWith('coil:');

/** La description enregistrée d'une machine. */
export interface MachineSheet {
  line: string;
  unit: number;
  speed: number;
  parity: string;
  stopBits: number;
  every: number;
  rule: { model: string | null; values: ValueRule[] };
  controls?: MachineControl[] | null;
  /** Permis par une personne, avec son mot de passe. */
  commanded?: boolean;
}

export interface MachineView {
  id: string;
  boxId: string | null;
  boxName: string | null;
  boxOnline: boolean;
  /** Son boîtier peut écrire : réglé sur place. */
  boxWrites: boolean;
  sheet: MachineSheet;
}

/** Ce qu'une valeur vaut en ce moment. */
export interface TrialItem {
  name: string;
  value: number | null;
  unit: string | null;
  decimals: number;
  state: string | null;
}

export const trialText = (item: TrialItem): string => (item.value === null ? item.state ?? '' : withUnit(numberText(item.value, item.decimals), item.unit));
export const numberText = (value: number, decimals: number): string => value.toLocaleString(locale(), { maximumFractionDigits: decimals });

/** 32 valeurs au plus par machine, comme pour un capteur. */
export const MAX_VALUES = 32;
export const SPEEDS = [1200, 2400, 4800, 9600, 19200, 38400, 57600, 115200];

/** Une règle à remplir pour cette façon de lire. */
export const ruleOf = (path: string, change: Partial<ValueRule>): ValueRule =>
  ({ topic: '', path, use: 'measure', measure: null, name: null, unit: null, decimals: 1, factor: 1, add: 0, skip: null, on: null, off: null, code: null, ...change });

/** Une case suivie pendant l'exploration. */
export interface Followed extends MachineCell {
  key: string;
  /** Le plus grand écart vu depuis le début : ce que l'on fait bouger monte en tête. */
  moved: number;
  first: number;
}

export const keyOf = (cell: { area: Area; address: number }): string => `${cell.area}:${cell.address}`;

/** L'écart entre deux lectures, par le plus court chemin : une case signée qui passe sous zéro repart de 65 535. */
const gap = (a: number, b: number) => Math.min(Math.abs(a - b), 65536 - Math.abs(a - b));

/** Ajoute ces lectures à ce que l'on suit, sans changer l'ordre. */
export function follow(known: Followed[], read: MachineCell[]): Followed[] {
  const fresh = new Map(read.map((cell) => [keyOf(cell), cell]));
  const kept = known.map((one) => {
    const now = fresh.get(one.key);
    fresh.delete(one.key);
    return now ? { ...one, word: now.word, measure: now.measure, moved: Math.max(one.moved, gap(now.word, one.first)) } : one;
  });
  return [...kept, ...[...fresh.values()].map((cell) => ({ ...cell, key: keyOf(cell), moved: 0, first: cell.word }))];
}

/** Ce qui bouge d'abord, puis ce qui ressemble à une mesure, puis les autres. Un zéro n'apprend rien : à la fin. */
export const ranked = (cells: Followed[]): Followed[] =>
  [...cells].sort((a, b) => b.moved - a.moved || Number(!!b.measure) - Number(!!a.measure) || Number(!!b.word) - Number(!!a.word));

/** Les cases à lire, par lots que le boîtier accepte. */
export const BATCH = 20;
export const batches = (cells: string[]): string[][] => Array.from({ length: Math.ceil(cells.length / BATCH) }, (_, i) => cells.slice(i * BATCH, (i + 1) * BATCH));

/** « Adaptateur RS485 » ou « Réseau local » ; l'adresse aide seulement quand il y en a plusieurs. */
export const lineText = (line: MachineLine, several: boolean): string => {
  const kind = line.wired ? t('Adaptateur RS485') : t('Réseau local');
  return several ? `${kind} (${line.id})` : kind;
};

/** Les boîtiers des lieux que gère la personne ; rien pour les autres, ni dans un espace d'essai. */
@Injectable({ providedIn: 'root' })
export class MachineBoxes {
  private readonly session = inject(Session);
  private readonly resource = httpResource<MachineBox[]>(() => (this.allowed() ? { url: '/api/machines/boxes' } : undefined));

  /** Null tant que rien n'est arrivé. */
  readonly all = latest(this.resource, this.session.profile);
  readonly reload = reloader(this.resource);

  /** Peut ajouter des machines. */
  allowed(): boolean {
    return !!this.session.profile() && this.session.canManage() && this.session.member() && !this.session.sandbox();
  }
}
