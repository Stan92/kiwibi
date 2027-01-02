import { HttpClient, httpResource } from '@angular/common/http';
import { Injectable, computed, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Values, Vocabulary, summary, withChoices } from './catalog';
import { bulbOf, elementKey, isLamp, lightCodes, orderCode, split } from './elements';
import { latest } from './latest';
import { DeviceCommand, DeviceKind } from './models';
import { refreshOnChange, reloader } from './refresh';
import { Session } from './session';
import { mark, t } from './translation';

/** Un réglage d'un appareil, ou d'une ampoule (« element » dans ses valeurs). */
export interface SceneStep {
  deviceId: string;
  type: string;
  data: Values;
}

/** Une ambiance : plusieurs réglages d'un lieu, d'un seul geste. Rien ne dit qu'elle « est active » : une lampe a pu changer depuis. */
export interface Scene {
  id: string;
  placeId: string;
  name: string;
  /** Une clé de « sceneIcons ». */
  icon: string;
  /** Vide pour qui peut seulement la lancer. */
  steps: SceneStep[];
  /** Jusqu'à quand « Remettre comme avant » est proposé. */
  backUntil: string | null;
}

/** Ce qui peut entrer dans une ambiance, avec ses réglages du moment. */
export interface SceneThing {
  deviceId: string;
  deviceName: string;
  placeId: string;
  roomId: string | null;
  element: string | null;
  /** Celui de l'ampoule, ou du réglage. */
  name: string;
  online: boolean;
  kind: DeviceKind;
  /** Les ordres qui le règlent. */
  orders: string[];
  /** Les choix que la carte annonce elle-même : ses stations. */
  lists: Values;
  steps: SceneStep[];
}

export interface SceneLine {
  name: string;
  steps: SceneStep[];
  commands: string[];
  error: string | null;
}

export interface SceneResult {
  lines: SceneLine[];
  backUntil: string | null;
}

export const maxPerPlace = 12;

/** Mêmes codes que le serveur (SceneRules). Le nom est proposé à qui n'en a pas écrit ; la teinte est celle d'une vignette. */
export const sceneIcons: Record<string, { icon: string; name: string; tone: string }> = {
  film: { icon: 'bi-film', name: mark('Soirée film'), tone: 'switch' },
  sun: { icon: 'bi-sun', name: mark('Matin'), tone: 'camera' },
  moon: { icon: 'bi-moon-stars', name: mark('Bonne nuit'), tone: 'gateway' },
  meal: { icon: 'bi-fork-knife', name: mark('À table'), tone: 'watch' },
  leave: { icon: 'bi-door-open', name: mark('Je pars'), tone: 'other' },
  party: { icon: 'bi-balloon', name: mark('Fête'), tone: 'display' },
  read: { icon: 'bi-book', name: mark('Lecture'), tone: 'humidity' },
  work: { icon: 'bi-briefcase', name: mark('Travail'), tone: 'other' },
  relax: { icon: 'bi-cup-hot', name: mark('Détente'), tone: 'temperature' },
  music: { icon: 'bi-music-note-beamed', name: mark('Musique'), tone: 'switch' },
};

export const lookOf = (icon: string) => sceneIcons[icon] ?? sceneIcons['film'];

/** Une ampoule se règle d'un bloc ; un appareil, réglage par réglage. */
export const keyOf = ({ deviceId, type, data }: SceneStep): string => `${deviceId}/${data[elementKey] ?? type}`;
export const keyOfThing = ({ deviceId, element, steps }: SceneThing): string => `${deviceId}/${element ?? steps[0].type}`;

/** Les étapes d'une ambiance, réunies par ampoule ou par réglage. */
export function grouped(steps: SceneStep[]): Record<string, SceneStep[]> {
  const all: Record<string, SceneStep[]> = {};
  for (const step of steps) (all[keyOf(step)] ??= []).push(step);
  return all;
}

/** La valeur d'un réglage d'ampoule. */
export const valueOf = ({ data }: SceneStep): string => Object.entries(data).find(([key]) => key !== elementKey)?.[1] ?? '';

const whiteText = (kelvin: number): string => (kelvin < 3300 ? t('blanc chaud') : kelvin > 5000 ? t('blanc froid') : t('blanc neutre'));

export interface Look {
  text: string;
  /** La couleur choisie, à montrer en pastille. */
  color: string | null;
  /** Pour une ampoule : ce qu'elle éclaire, null si elle est éteinte. Absent : ce n'est pas une ampoule. */
  light?: string | null;
}

/** « Allumée · 20 % · blanc chaud », ou « 40 % » pour un volume. Des réglages qui vont ensemble. */
export function lookOfSteps(steps: SceneStep[], words: Vocabulary): Look {
  const id = steps[0]?.data[elementKey];
  if (!id) {
    // « Allumer » est un geste : ici, on dit l'état, et d'abord lui.
    const state = steps.find((s) => s.type === 'switch');
    const on = state ? [valueOf(state) === 'on' ? t('En marche') : t("À l'arrêt")] : [];
    const others = steps.filter((s) => s !== state).flatMap((s) => { const order = words.order(s.type); return order ? summary(order, s.data) : []; });
    return { text: [...on, ...others].join(' · '), color: null };
  }
  const kind = words.kind(split(steps[0].type)?.kind ?? '');
  if (!kind) return { text: '', color: null };
  if (!isLamp(kind)) {
    const texts = steps.flatMap((s) => { const order = kind.orders.find((o) => orderCode(kind.kind, o.code) === s.type); return order ? summary(order, s.data) : []; });
    return { text: texts.join(' · '), color: null };
  }
  const state: Values = Object.fromEntries(steps.map((s) => [split(s.type)!.code, valueOf(s)]));
  const bulb = bulbOf(kind, { id, kind: kind.kind, name: '', reachable: null, state, orders: null });
  const white = bulb.lit && state[lightCodes.white];
  return { text: white ? `${bulb.text} · ${whiteText(+white)}` : bulb.text, color: bulb.lit ? state[lightCodes.color] || null : null, light: bulb.light };
}

/** Le nom d'un réglage : « Prise du sapin », ou « Montre · Volume » quand l'appareil en a plusieurs. */
export const titleOf = (thing: SceneThing): string =>
  thing.element ? thing.name : thing.steps[0].type === 'switch' ? thing.deviceName : `${thing.deviceName} · ${thing.name}`;

/** Ce que l'on met d'abord dans une ambiance : les lampes et les prises. Le reste (volume, habillage…) est à part. */
export const isFirst = (thing: SceneThing): boolean => !!thing.element || thing.steps[0].type === 'switch';

/** L'ordre à remplir, pour un réglage d'appareil. */
export function orderOf(thing: SceneThing, type: string, words: Vocabulary) {
  const parts = thing.element ? split(type) : null;
  const order = parts ? words.kind(parts.kind)?.orders.find((o) => o.code === parts.code) : words.order(type);
  return order ? withChoices({ ...order, code: type }, thing.lists) : null;
}

/** Change une valeur d'une ampoule : le blanc et la couleur s'excluent, et éteinte, le reste ne compte plus. */
export function withLight(steps: SceneStep[], thing: SceneThing, code: string, value: string, parameter: string): SceneStep[] {
  const kind = split(thing.steps[0].type)!.kind;
  const at = (one: SceneStep) => split(one.type)!.code;
  const made: SceneStep = { deviceId: thing.deviceId, type: orderCode(kind, code), data: { [parameter]: value, [elementKey]: thing.element! } };
  if (code === lightCodes.on && value === 'off') return [made];
  const rival = code === lightCodes.white ? lightCodes.color : code === lightCodes.color ? lightCodes.white : null;
  const kept = steps.filter((s) => at(s) !== code && at(s) !== rival);
  return code === lightCodes.on ? [made, ...kept] : [...kept, made];
}

export type LineState = 'done' | 'same' | 'waiting' | 'failed';

/** Où en est une ligne, d'après ce que ses commandes sont devenues. */
export function stateOfLine({ commands, error }: SceneLine, states: Record<string, DeviceCommand['status']>): LineState {
  if (error) return 'failed';
  if (!commands.length) return 'same';
  const all = commands.map((id) => states[id] ?? 'pending');
  if (all.some((s) => s !== 'done' && s !== 'pending' && s !== 'sent')) return 'failed';
  return all.every((s) => s === 'done') ? 'done' : 'waiting';
}

/** Les ambiances de tous les lieux visibles. */
@Injectable({ providedIn: 'root' })
export class Scenes {
  private readonly http = inject(HttpClient);
  private readonly session = inject(Session);
  private readonly resource = httpResource<Scene[]>(() => (this.session.profile() ? { url: '/api/scenes' } : undefined));
  /** Null tant que rien n'est arrivé. */
  readonly all = latest(this.resource, this.session.profile);
  readonly failed = computed(() => !!this.resource.error());
  readonly reload = reloader(this.resource);

  constructor() {
    refreshOnChange(this.reload);
  }

  readonly find = (id: string | null | undefined): Scene | undefined => this.all()?.find((one) => one.id === id);
  readonly nameOf = (id: string): string | undefined => this.find(id)?.name;

  things(): Promise<SceneThing[]> {
    return firstValueFrom(this.http.get<SceneThing[]>('/api/scenes/things'));
  }

  async save(id: string | null, scene: Pick<Scene, 'placeId' | 'name' | 'icon' | 'steps'>): Promise<Scene> {
    const saved = await firstValueFrom(id ? this.http.put<Scene>(`/api/scenes/${id}`, scene) : this.http.post<Scene>('/api/scenes', scene));
    this.reload();
    return saved;
  }

  async run(id: string, undo = false): Promise<SceneResult> {
    const result = await firstValueFrom(this.http.post<SceneResult>(`/api/scenes/${id}/${undo ? 'undo' : 'run'}`, null));
    this.reload();
    return result;
  }
}
