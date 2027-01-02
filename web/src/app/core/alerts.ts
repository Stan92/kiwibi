import { httpResource } from '@angular/common/http';
import { Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { Vocabulary } from './catalog';
import type { HouseMode } from './modes';
import { modeNames } from './modes';
import { latest } from './latest';
import { Live } from './live';
import { reloader } from './refresh';
import { Session } from './session';
import { Silence, SilenceDraft, silenceText } from './silence';
import { t } from './translation';

export type AlertKind = 'offline' | 'measure' | 'event' | 'online' | 'state' | 'change' | 'silence' | 'mode' | 'battery';
export type Comparison = 'above' | 'below';

/** Ce qu'une règle surveille. */
export interface Condition {
  kind: AlertKind;
  signal: string | null;
  comparison: Comparison | null;
  threshold: number | null;
  /** Pour un état : la valeur qui ne doit pas durer, « open ». */
  state?: string | null;
  /** Le nom du seul élément surveillé, ou de celui en cause. */
  elementName?: string | null;
}

/** Une règle pas encore créée. Elle vaut pour un lieu entier, ou pour un seul appareil. */
export interface RuleDraft extends Condition {
  name: string;
  placeId: string | null;
  /** Dans ce lieu, une seule pièce ; sans elle, tout le lieu. */
  roomId?: string | null;
  deviceId: string | null;
  minutes: number;
  /** Pour un état d'un seul appareil : le seul élément surveillé. Null : tous. */
  element?: string | null;
  /** Prévient aussi pendant les heures calmes. */
  urgent?: boolean;
  /** Pour « aucun signe » : les heures et les détecteurs. */
  silence?: SilenceDraft | null;
  /** Seulement quand la maison est dans l'un de ces modes ; vide : toujours. */
  modes?: HouseMode[] | null;
}

/** Plusieurs appareils d'un lieu muets en même temps : une seule ligne pour toutes leurs alertes. */
export interface Outage {
  id: string;
  since: string;
  /** Le retour du dernier. Null : la coupure dure. */
  endedAt: string | null;
  devices: { id: string; name: string }[];
  /** Combien répondaient dans ce lieu juste avant. */
  total: number;
  /** Plus rien n'y répondait. */
  whole: boolean;
  cause: 'unknown' | 'power' | 'network';
}

export interface AlertRule extends RuleDraft {
  id: string;
  /** Le nom du lieu ou de l'appareil. */
  target: string;
  enabled: boolean;
  silence?: Silence | null;
  /** « Personne à la maison » : la surveillance reprend seule à ce moment. */
  awayUntil?: string | null;
}

export interface Alert extends Condition {
  id: string;
  ruleName: string;
  deviceId: string;
  deviceName: string;
  placeName: string;
  /** Le début du problème, souvent avant l'ouverture de l'alerte. */
  since: string;
  openedAt: string;
  closedAt: string | null;
  value: number | null;
  count: number;
  /** Pour une variation : la valeur d'où la mesure est partie, et la durée surveillée. */
  before?: number | null;
  minutes?: number;
  urgent?: boolean;
  outage?: Outage | null;
  /** « Aucun signe » : plus aucun détecteur ne répond, on ne sait rien de la personne. */
  blind?: boolean;
}

/** Ce dont parle une alerte. « Aucun signe » vaut pour un lieu, pas pour le détecteur qui a parlé en dernier. */
export const alertSubject = ({ kind, placeName, deviceName }: Pick<Alert, 'kind' | 'placeName' | 'deviceName'>): string => (kind === 'silence' ? placeName : deviceName);

export interface AlertPreference {
  /** « 22:00 », ou null. */
  quietFrom: string | null;
  quietTo: string | null;
  timeZone: string;
  /** Les alertes urgentes préviennent quand même. */
  urgentAnytime: boolean;
  /** Le nom des règles urgentes de ses lieux. */
  urgentRules: string[];
}

/** Les durées sur lesquelles une variation se mesure, en minutes. */
export const changeSpans = [15, 30, 60, 180, 360, 720, 1440];

/** Combien de temps avant la fin d'une batterie être prévenu, en minutes ; le premier est proposé d'office. */
export const batteryNotices = [120, 360, 1440];
export const batteryNotice = batteryNotices[0];

/** « 5 minutes », « 1 heure », « 1 h 30 ». */
export function delayText(minutes: number): string {
  const [hours, rest] = [Math.floor(minutes / 60), minutes % 60];
  if (!hours) return minutes > 1 ? t('{{minutes}} minutes', { minutes }) : t('{{minutes}} minute', { minutes });
  if (rest) return t('{{hours}} h {{minutes}}', { hours, minutes: String(rest).padStart(2, '0') });
  return hours > 1 ? t('{{hours}} heures', { hours }) : t('1 heure');
}

/** « Entrée : Ouverte », ou « Porte : Ouverte » si la règle vaut pour toutes. Un oui ou non garde le nom de son état. */
export function stateText(condition: Condition, words: Vocabulary): string {
  const known = words.lasting().find((s) => s.code === condition.signal);
  const value = known?.values.find((v) => v.code === condition.state)?.name ?? condition.state ?? '';
  const name = known?.name ?? condition.signal ?? '';
  if (!condition.elementName) return t('{{name}} : {{value}}', { name, value });
  return t('{{name}} : {{value}}', { name: condition.elementName, value: known?.yesNo ? `${name} (${value})` : value });
}

/** « Température au-dessus de 30 °C pendant plus de 10 minutes ». */
export function ruleText(rule: Watch & { modes?: HouseMode[] | null }, words: Vocabulary): string {
  const text = watchText(rule, words);
  return rule.modes?.length ? t('{{text}}, seulement en {{modes}}', { text, modes: modeNames(rule.modes) }) : text;
}

type Watch = Condition & { minutes: number; silence?: SilenceDraft | null };

function watchText(rule: Watch, words: Vocabulary): string {
  if (rule.kind === 'silence') return silenceText(rule);
  if (rule.kind === 'offline') return t('Hors ligne depuis plus de {{delay}}', { delay: delayText(rule.minutes) });
  if (rule.kind === 'online') {
    return rule.minutes ? t('De retour en ligne après plus de {{delay}} d\'absence', { delay: delayText(rule.minutes) }) : t('Dès son arrivée en ligne');
  }
  if (rule.kind === 'battery') return t('Batterie vide dans moins de {{delay}}', { delay: delayText(rule.minutes) });
  if (rule.kind === 'state') {
    const text = stateText(rule, words);
    return rule.minutes ? t('{{text}} pendant plus de {{delay}}', { text, delay: delayText(rule.minutes) }) : text;
  }
  const name = words.name(rule.signal ?? '');
  if (rule.kind === 'event') return t('{{name}} : dès que c\'est signalé', { name });
  const limit = words.measure({ metric: rule.signal ?? '', value: rule.threshold ?? 0 });
  const below = rule.comparison === 'below';
  if (rule.kind === 'change') {
    const span = delayText(rule.minutes);
    return below ? t('{{name}} qui baisse de {{size}} en {{span}}', { name, size: limit, span }) : t('{{name}} qui monte de {{size}} en {{span}}', { name, size: limit, span });
  }
  if (!rule.minutes) return below ? t('{{name}} au-dessous de {{limit}}', { name, limit }) : t('{{name}} au-dessus de {{limit}}', { name, limit });
  const delay = delayText(rule.minutes);
  return below
    ? t('{{name}} au-dessous de {{limit}} pendant plus de {{delay}}', { name, limit, delay })
    : t('{{name}} au-dessus de {{limit}} pendant plus de {{delay}}', { name, limit, delay });
}

/** « Maison : 6 appareils ne répondent plus ». */
export function outageTitle(outage: Outage, place: string): string {
  const count = outage.devices.length;
  return outage.endedAt ? t("{{place}} : {{count}} appareils n'ont pas répondu", { place, count }) : t('{{place}} : {{count}} appareils ne répondent plus', { place, count });
}

/** Ce que Kiwibi en pense, sans jamais l'affirmer. */
export function outageCause(outage: Outage): string {
  if (outage.cause === 'power') return t('Sans doute une coupure de courant : les cartes ont redémarré.');
  if (outage.cause === 'network') return t("Sans doute une coupure d'Internet : les cartes n'ont pas redémarré.");
  if (outage.devices.length < outage.total) return t('{{count}} appareils sur {{total}} dans ce lieu.', { count: outage.devices.length, total: outage.total });
  return outage.whole && !outage.endedAt ? t('Plus rien ne répond dans ce lieu : sans doute Internet ou le courant.') : '';
}

/** « Température : 35 °C (seuil : 30 °C) ». */
export function alertText(alert: Alert, words: Vocabulary): string {
  if (alert.kind === 'offline') return t('Hors ligne');
  if (alert.kind === 'silence') {
    if (alert.blind) return t('Kiwibi ne peut plus surveiller : aucun détecteur ne répond. Cela ne dit rien de la personne.');
    return alert.elementName ? t('Aucun signe. Le dernier : {{name}}', { name: alert.elementName }) : t('Aucun signe');
  }
  if (alert.kind === 'online') return alert.count > 1 ? t('En ligne, {{count}} fois', { count: alert.count }) : t('En ligne');
  if (alert.kind === 'state') return stateText(alert, words);
  if (alert.kind === 'battery') {
    const text = t('Batterie vide dans moins de {{delay}}', { delay: delayText(alert.minutes ?? batteryNotice) });
    return alert.value === null ? text : t('{{text}} ({{level}})', { text, level: words.measure({ metric: 'battery', value: alert.value }) });
  }
  const name = words.name(alert.signal ?? '');
  if (alert.kind === 'event') return alert.count > 1 ? t('{{name}}, {{count}} fois', { name, count: alert.count }) : name;
  const metric = alert.signal ?? '';
  if (alert.kind === 'change') {
    const said = (value: number | null | undefined) => (value === null || value === undefined ? '?' : words.measure({ metric, value }));
    const moved = t('{{name}} : {{from}} → {{to}}', { name, from: said(alert.before), to: said(alert.value) });
    // La fin d'une variation n'est pas un retour à la normale : on dit où la mesure en est restée.
    if (!alert.closedAt) return t('{{text}} en moins de {{span}}', { text: moved, span: delayText(alert.minutes ?? 60) });
    return alert.comparison === 'below'
      ? t('{{name}} : ne baisse plus, {{value}} à la fin', { name, value: said(alert.value) }) : t('{{name}} : ne monte plus, {{value}} à la fin', { name, value: said(alert.value) });
  }
  const limit = words.measure({ metric, value: alert.threshold ?? 0 });
  // Découvert une fois fini : une pointe, ou des mesures arrivées après une coupure. La valeur est la plus éloignée du seuil.
  if (alert.value !== null && alert.closedAt && Date.parse(alert.closedAt) <= Date.parse(alert.openedAt)) {
    return t("{{name}} : jusqu'à {{value}} (seuil : {{limit}})", { name, value: words.measure({ metric, value: alert.value }), limit });
  }
  return alert.value === null
    ? t('{{name}} (seuil : {{limit}})', { name, limit })
    : t('{{name}} : {{value}} (seuil : {{limit}})', { name, value: words.measure({ metric, value: alert.value }), limit });
}

/** Augmente quand une règle a été créée ailleurs que dans la page qui les liste. */
@Injectable({ providedIn: 'root' })
export class RuleChanges {
  readonly count = signal(0);

  /** À appeler à la création d'un composant : relit sa liste après chaque changement. */
  follow(reload: () => void): void {
    const seen = this.count();
    effect(() => {
      if (this.count() > seen) untracked(reload);
    });
  }
}

/** Combien d'alertes sont en cours, pour le menu. Relu dès que le serveur annonce un changement. */
@Injectable({ providedIn: 'root' })
export class OpenAlerts {
  private readonly session = inject(Session);
  private readonly resource = httpResource<number>(() => (this.session.profile() ? { url: '/api/alerts/open' } : undefined));
  private readonly answer = latest(this.resource, this.session.profile);
  readonly count = computed(() => this.answer() ?? 0);

  constructor() {
    const live = inject(Live);
    const reload = reloader(this.resource);
    effect(() => {
      if (live.changes() > 0) untracked(reload);
    });
  }
}
