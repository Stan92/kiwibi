import { httpResource } from '@angular/common/http';
import { Injectable, computed, inject } from '@angular/core';
import { decode } from './drawing';
import type { ElementKind } from './elements';
import { latest } from './latest';
import { Latest } from './models';
import { Session } from './session';
import { decode as stations } from './stations';
import { language, locale } from './locale';
import { mark, t } from './translation';

/** Une grandeur mesurée, ou un événement annoncé par une carte. */
export interface Signal {
  code: string;
  kind: 'measure' | 'event';
  name: string;
  unit: string | null;
  decimals: number;
  alert: boolean;
}

export interface OrderParameter {
  code: string;
  name: string;
  kind: 'text' | 'number' | 'choice' | 'switch' | 'time' | 'days' | 'drawing' | 'stations' | 'color';
  required: boolean;
  /** Pour un texte, « max » est une longueur. */
  min: number | null;
  max: number | null;
  choices: { code: string; name: string }[];
  unit: string | null;
  /** Le réglage où la carte annonce les valeurs possibles, une par ligne. */
  choicesFrom?: string | null;
}

export interface Order {
  code: string;
  name: string;
  parameters: OrderParameter[];
  /** À confirmer avant l'envoi. */
  warning: string | null;
  /** « Radio » : la fonction qu'il commande. */
  group?: string | null;
  /** Envoyé par Kiwibi lui-même, au cours d'un autre geste : jamais proposé. */
  internal?: boolean;
  /** Seulement de la main d'une personne : ni automatisme, ni durée, ni ambiance. */
  manual?: boolean;
}

/** Ce qu'une carte décrit elle-même : son modèle, et ce qui lui est propre. Ses codes ne valent que pour elle. */
export interface Contract {
  /** Change avec le contrat : comparé à celui de l'appareil pour savoir s'il faut relire. */
  at: string | null;
  model: string;
  name: string;
  maker: string | null;
  signals: Signal[];
  orders: Order[];
  /** Une phrase par mesure, événement (leur code) ou ordre (« code: ») : écrite par l'auteur de la carte. */
  about: Record<string, string>;
  /** Les mêmes, dans la langue de la carte : ce que garde un texte écrit dans Kiwibi pour dire qu'elle a changé le sien. */
  aboutOrigin: Record<string, string>;
  /** L'empreinte de ces descriptions : l'accord donné à l'assistant ne vaut que pour elle. */
  aboutPrint: string | null;
  /** Ce que la carte conseille de ne confier à aucun service d'IA : un code, ou « ordre:paramètre ». */
  confidential: string[];
  /** Ce qu'un administrateur peut décrire : chaque mesure, événement et ordre (« code: »). */
  describable: string[];
  /** Les sortes d'objets qu'elle porte derrière elle : ses ampoules, par exemple. */
  kinds?: ElementKind[];
  /** Sa catégorie, si elle en annonce une que Kiwibi connaît : elle l'emporte sur celle choisie dans Kiwibi. */
  category?: string | null;
}

/** Le nom de ce qu'une carte garde pour soi : « Présence », ou « Tonalité » pour un paramètre d'ordre. */
export function closedName(key: string, words: Vocabulary): string {
  const [code, parameter] = key.split(':');
  if (parameter === undefined) return words.name(code);
  const order = words.order(code);
  if (!order) return code;
  return order.parameters.length > 1 ? `${order.name}, ${order.parameters.find((p) => p.code === parameter)?.name ?? parameter}` : order.name;
}

/** Le nom de ce qu'explique une description : une mesure ou un événement (son code), un ordre (« code: »). */
export const aboutName = (key: string, words: Vocabulary) =>
  key.endsWith(':') ? words.order(key.slice(0, -1))?.name ?? key : words.name(key);

/** Le rôle principal d'un appareil, pour son icône. La liste est tenue par Kiwibi. */
export interface Category {
  code: string;
  name: string;
  icon: string;
  color: string;
}

export type Values = Record<string, string>;

/** Des clés : à traduire là où elles s'affichent (t(day), « day | translate »). */
export const weekDays = [mark('lun'), mark('mar'), mark('mer'), mark('jeu'), mark('ven'), mark('sam'), mark('dim')];

function days(value: string): string {
  if (!value) return t('aucun jour');
  if (value.length === weekDays.length) return t('tous les jours');
  return [...value].sort().map((day) => t(weekDays[+day - 1])).join(', ');
}

/** Un nombre et son unité : « 20 % » en français, « 20% » en anglais (le signe y colle au nombre), « 21,4 °C » partout. */
export function withUnit(number: string, unit: string | null | undefined): string {
  if (!unit) return number;
  return unit === '%' && language() === 'en' ? `${number}%` : `${number} ${unit}`;
}

/** La valeur d'un paramètre, en clair. */
export function valueText(parameter: OrderParameter, value: string): string {
  switch (parameter.kind) {
    case 'switch':
      return value === 'on' ? t('Activé') : t('Désactivé');
    case 'number':
      return withUnit(Number(value).toLocaleString(locale()), parameter.unit);
    case 'choice':
      return parameter.choices.find((c) => c.code === value)?.name ?? value;
    case 'days':
      return days(value);
    case 'drawing': {
      const strokes = decode(value).length;
      return strokes > 1 ? t('{{count}} traits', { count: strokes }) : strokes ? t('1 trait') : t('Aucun trait');
    }
    case 'color':
      return `#${value}`;
    case 'stations': {
      const count = stations(value).length;
      return count > 1 ? t('{{count}} stations', { count }) : count ? t('{{count}} station', { count }) : t('Aucune station');
    }
    default:
      return value;
  }
}

/** « Activé · 07:30 · lun, mar ». Ce qui n'est pas rempli est omis. */
export const summary = (order: Order, values: Values, colorApart = false): string =>
  order.parameters.filter((p) => values[p.code] && !(colorApart && p.kind === 'color')).map((p) => valueText(p, values[p.code])).join(' · ');

/** La couleur choisie dans un ordre, six chiffres sans « # » : les journaux la montrent en pastille. */
export const colorOf = (order: Order, values: Values): string | null =>
  values[order.parameters.find((p) => p.kind === 'color' && values[p.code])?.code ?? ''] ?? null;

/** Les valeurs de départ d'un formulaire : une bascule éteinte, le premier choix d'une liste. */
export function defaults(order: Order): Values {
  const values: Values = {};
  for (const p of order.parameters) {
    if (p.kind === 'switch') values[p.code] = 'off';
    if (p.kind === 'choice') values[p.code] = p.choices[0]?.code ?? '';
  }
  return values;
}

/** Ce qui se programme. Même règle que le serveur : ni l'extinction, dont la carte ne revient pas seule, ni un dessin. */
export const canPrepare = (order: Order): boolean =>
  !order.internal && order.code !== 'shutdown' && order.parameters.every((p) => p.kind !== 'drawing' && p.kind !== 'stations');

/**
 * Les valeurs en vigueur d'un réglage, d'après l'état annoncé par la carte : « volume », ou « alarm_time » (ordre,
 * puis paramètre) s'il a plusieurs paramètres. Null si la carte n'en dit rien : ce n'est pas un réglage.
 */
export function settingOf(order: Order, state: Values): Values | null {
  const single = order.parameters.length === 1;
  const known = order.parameters
    .map((p) => [p.code, state[single ? order.code : `${order.code}_${p.code}`]] as const)
    .filter(([, value]) => value !== undefined);
  return known.length ? Object.fromEntries(known) : null;
}

/** Pour préparer une commande : les valeurs en vigueur, à défaut celles de départ. Il ne reste à changer que ce qui doit l'être. */
export const startValues = (order: Order, state: Values): Values => ({ ...defaults(order), ...settingOf(order, state) });

/** L'ordre, avec les choix que la carte annonce elle-même : ses stations de radio, par exemple. */
export function withChoices(order: Order, state: Values): Order {
  if (!order.parameters.some((p) => p.choicesFrom && state[p.choicesFrom])) return order;
  return {
    ...order,
    parameters: order.parameters.map((p) => {
      const list = p.choicesFrom && state[p.choicesFrom];
      if (!list) return p;
      const names = new Set(list.split('\n').map((line) => line.split('\t')[0]).filter(Boolean));
      return { ...p, kind: 'choice', choices: [...names].map((name) => ({ code: name, name })) };
    }),
  };
}

export interface OrderGroup {
  name: string;
  orders: Order[];
}

/** Les ordres par fonction, dans l'ordre où la carte les annonce. Ceux qui n'ont pas de groupe touchent à l'appareil : en dernier. */
export function groupOrders(orders: Order[]): OrderGroup[] {
  const groups = [...new Set(orders.map((o) => o.group ?? null))].sort((a, b) => +(a === null) - +(b === null));
  return groups.map((group) => ({ name: group ?? t('Appareil'), orders: orders.filter((o) => (o.group ?? null) === group) }));
}

/** Les noms et les unités. Ce qui n'est pas au catalogue garde son nom technique, sans unité. */
/** Un état d'élément qui se surveille dans la durée : « door.contact », et les valeurs qu'il peut prendre. */
export interface LastingState {
  code: string;
  name: string;
  /** Pour un oui ou non, « oui » ne dit rien sans le nom de l'état. */
  yesNo: boolean;
  values: { code: string; name: string }[];
}

/** Même règle que le serveur : ce qui n'a que quelques valeurs, états décrits et ordres d'un seul réglage. */
function lastingOf(kind: ElementKind): LastingState[] {
  const settings = kind.orders.filter((o) => o.parameters.length === 1 && !o.parameters[0].choicesFrom)
    .map((o) => ({ code: o.code, name: o.name, kind: o.parameters[0].kind, choices: o.parameters[0].choices }));
  return [...(kind.states ?? []), ...settings]
    .filter((s) => (s.kind === 'choice' || s.kind === 'switch') && kind.kind.length + 1 + s.code.length <= 40)
    .map((s) => ({
      code: `${kind.kind}.${s.code}`, name: s.name, yesNo: s.kind === 'switch',
      values: s.kind === 'switch' ? [{ code: 'on', name: t('oui') }, { code: 'off', name: t('non') }] : s.choices.map(({ code, name }) => ({ code, name })),
    }));
}

export class Vocabulary {
  private readonly signals: Map<string, Signal>;
  private readonly orders: Map<string, Order>;

  constructor(signals: Signal[] = [], orders: Order[] = [], private readonly kinds: ElementKind[] = []) {
    this.signals = new Map(signals.map((s) => [s.code, s]));
    this.orders = new Map(orders.map((o) => [o.code, o]));
  }

  order(code: string): Order | undefined {
    return this.orders.get(code);
  }

  /** Une sorte d'éléments que la carte porte : ses ampoules. */
  kind(code: string): ElementKind | undefined {
    return this.kinds.find((k) => k.kind === code);
  }

  /** « temperature.outside » est une « temperature » : la suite distingue deux capteurs d'une même carte. */
  signal(code: string): Signal | undefined {
    return this.signals.get(code.split('.', 1)[0]);
  }

  /** Les mesures, ou les événements, que les cartes savent annoncer. */
  list(kind: Signal['kind']): Signal[] {
    return [...this.signals.values()].filter((s) => s.kind === kind);
  }

  /** Les états d'éléments qui se surveillent. Décrits par deux cartes sous le même code : la première l'emporte. */
  lasting(): LastingState[] {
    const all = this.kinds.flatMap(lastingOf);
    return all.filter((s, i) => all.findIndex((o) => o.code === s.code) === i);
  }

  name(code: string): string {
    const signal = this.signal(code);
    const channel = code.split('.')[1];
    return signal ? signal.name + (channel ? ` (${channel})` : '') : code;
  }

  /** « 21,4 °C » */
  measure({ metric, value }: Pick<Latest, 'metric' | 'value'>): string {
    const unit = this.signal(metric)?.unit;
    return withUnit(this.number(metric, value), unit);
  }

  /** « de 18 à 21,5 °C », ou une seule valeur si les deux s'écrivent pareil. */
  range(metric: string, min: number, max: number): string {
    const high = this.measure({ metric, value: max });
    return this.number(metric, min) === this.number(metric, max) ? high : t('de {{min}} à {{max}}', { min: this.number(metric, min), max: high });
  }

  private number(metric: string, value: number): string {
    return value.toLocaleString(locale(), { maximumFractionDigits: this.signal(metric)?.decimals ?? 1 });
  }
}

/** Ce que rend « /api/catalog ». */
export interface CatalogContent {
  signals: Signal[];
  orders: Order[];
  categories: Category[];
  contracts?: Record<string, Contract>;
}

/** Ce que rend « /api/devices/reports » : par appareil, son lieu et ce qu'il peut annoncer (codes de mesure et d'événement). */
export type DeviceReports = Record<string, { placeId: string; roomId?: string | null; signals: string[] }>;

/**
 * Le vocabulaire commun, et tout ce que les cartes du compte ont décrit : pour nommer une mesure sans savoir de
 * quelle carte elle vient. Si deux cartes ont choisi le même code, la première l'emporte.
 */
export function everyWord(content: CatalogContent | null | undefined): Vocabulary {
  const { signals = [], orders = [] } = content ?? {};
  const described = Object.values(content?.contracts ?? {});
  return new Vocabulary(
    [...described.flatMap((c) => c.signals).reverse(), ...signals], [...described.flatMap((c) => c.orders).reverse(), ...orders],
    described.flatMap((c) => c.kinds ?? []));
}

/** Le vocabulaire d'un appareil : celui de sa carte si elle s'est décrite, sinon le commun. */
export function deviceWords(content: CatalogContent | null | undefined, device: string): Vocabulary {
  const { signals = [], orders = [] } = content ?? {};
  const contract = content?.contracts?.[device];
  return contract ? new Vocabulary([...signals, ...contract.signals], [...orders, ...contract.orders], contract.kinds) : new Vocabulary(signals, orders);
}

/** Le catalogue du serveur : y ajouter une grandeur ou un ordre ne demande pas de modifier cette application. */
@Injectable({ providedIn: 'root' })
export class Catalog {
  private readonly session = inject(Session);
  private readonly resource = httpResource<CatalogContent>(() => (this.session.profile() ? { url: '/api/catalog', params: { language: language() } } : undefined));
  private readonly content = latest(this.resource);
  /** Le catalogue est lu : avant, aucun appareil n'a rien à proposer. */
  readonly ready = computed(() => !!this.content());
  /** Le vocabulaire commun à toutes les cartes. */
  readonly words = computed(() => new Vocabulary(this.content()?.signals, this.content()?.orders));
  readonly categories = computed(() => this.content()?.categories ?? []);
  private readonly contracts = computed(() => this.content()?.contracts ?? {});
  private readonly own = computed(() =>
    new Map(Object.keys(this.contracts()).map((device) => [device, deviceWords(this.content(), device)] as const)));
  /** Voir everyWord. */
  readonly all = computed(() => everyWord(this.content()));

  /** Le vocabulaire d'un appareil : celui de sa carte si elle s'est décrite, sinon le commun. */
  of(device: string | null | undefined): Vocabulary {
    return (device && this.own().get(device)) || this.words();
  }

  /**
   * Les mesures, ou les événements, que cet appareil peut annoncer : ce que décrit sa carte, ce qu'il a déjà envoyé.
   * Sans appareil, ceux des appareils du lieu donné, ou d'une de ses pièces. Pour ne proposer, à surveiller, que ce qui a un sens.
   */
  reported(reports: DeviceReports | null | undefined, kind: Signal['kind'], device: string | null | undefined, place?: string | null, room?: string | null): Signal[] {
    const found = Object.entries(reports ?? {})
      .filter(([id, report]) => (device ? id === device : !!place && report.placeId === place && (!room || report.roomId === room)));
    const codes = new Set(found.flatMap(([, report]) => report.signals.map((code) => code.split('.', 1)[0])));
    return (device ? this.of(device) : this.all()).list(kind).filter((s) => codes.has(s.code));
  }

  /** Ce que la carte de cet appareil a annoncé d'elle-même. Null : tout vient du catalogue. */
  contractOf(device: string): Contract | null {
    return this.contracts()[device] ?? null;
  }

  /** À appeler avec les appareils affichés : si l'un a changé de contrat, le catalogue est relu. */
  follow(devices: { id: string; contractAt: string | null }[]): void {
    if (!this.content() || this.resource.isLoading()) return;
    if (devices.some((d) => (this.contracts()[d.id]?.at ?? null) !== d.contractAt)) this.resource.reload();
  }

  /** « Montre et horloge ». Null pour un code inconnu. */
  categoryName(code: string | null | undefined): string | null {
    return this.categories().find((c) => c.code === code)?.name ?? null;
  }
}
