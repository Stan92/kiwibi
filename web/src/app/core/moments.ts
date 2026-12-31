import { Alert, alertSubject, alertText, outageCause, outageTitle } from './alerts';
import { Vocabulary } from './catalog';
import { Point } from './chart';
import { DeviceElement, ElementKind } from './elements';
import { describe } from './events';
import { time as clock } from './format';
import { DeviceEvent } from './models';
import { HouseMode, ModeChange, modeName, modeOf, originText } from './modes';
import { ScenarioRun } from './scenarios';
import { t } from './translation';

/** Un appareil du lieu ; ses éléments servent seulement à nommer une ampoule. */
export interface MomentDevice {
  id: string;
  name: string;
  contractAt: string | null;
  elements: DeviceElement[];
}

export interface MomentMeasure {
  deviceId: string;
  metric: string;
  points: Point[];
}

/** Une porte, un détecteur. */
export interface MomentState {
  deviceId: string;
  element: string;
  name: string;
  /** « door.contact » : l'état suivi. */
  signal: string;
  /** Sa valeur au début du jour ; null si Kiwibi ne la connaît pas. */
  before: string | null;
  changes: { at: string; value: string }[];
}

/** Une journée d'un lieu : tout arrive d'un coup, l'heure se choisit ensuite sans rien redemander. */
export interface MomentsDay {
  placeId: string;
  devices: MomentDevice[];
  measures: MomentMeasure[];
  states: MomentState[];
  /** Null : ce lieu ne s'en sert pas. */
  mode: { before: HouseMode | null; changes: ModeChange[] } | null;
  events: DeviceEvent[];
  commands: { event: DeviceEvent; by: string | null; scheduled: boolean }[];
  alerts: Alert[];
  runs: { scenarioId: string; name: string; at: string; back: boolean; result: ScenarioRun['result'] }[];
  photos: { id: string; deviceId: string; at: string }[];
  /** Trop de choses ce jour-là : les plus anciennes manquent. */
  partial: boolean;
}

/** Une ligne de la journée, et un repère sur la réglette. */
export interface MomentLine {
  key: string;
  at: number;
  icon: string;
  title: string;
  detail: string;
  alert: boolean;
  color?: string | null;
}

export const minuteMs = 60_000;
/** Une mesure plus ancienne ne dit plus ce qu'il en était. */
const freshMs = 30 * minuteMs;
/** « Autour de ce moment ». */
export const aroundMs = 15 * minuteMs;

/** Le jour d'un instant, à l'heure de ce navigateur : 23 ou 25 heures aux changements d'heure. */
export function dayAround(moment: number): { from: number; to: number } {
  const from = new Date(moment);
  from.setHours(0, 0, 0, 0);
  const to = new Date(from);
  to.setDate(to.getDate() + 1);
  return { from: from.getTime(), to: to.getTime() };
}

/** La même heure, un autre jour. */
export function otherDay(moment: number, days: number): number {
  const date = new Date(moment);
  date.setDate(date.getDate() + days);
  return date.getTime();
}

/** « Ouverte », « Fermée ». */
export function stateValue(state: MomentState, value: string, words: Vocabulary): string {
  const known = words.lasting().find((s) => s.code === state.signal);
  const name = known?.values.find((v) => v.code === value)?.name ?? value;
  return known?.yesNo ? t('{{name}} : {{value}}', { name: known.name, value: name }) : name;
}

/** Une porte, ou un détecteur de présence. */
export const stateIcon = ({ signal }: MomentState): string => (/contact|door|window/.test(signal) ? 'bi-door-open' : 'bi-person-walking');

/** La dernière mesure d'avant, si elle date de moins de 30 minutes. */
export function valueAt(points: Point[], moment: number): number | null {
  const last = points.filter((p) => Date.parse(p.at) <= moment).at(-1);
  return last && moment - Date.parse(last.at) <= freshMs ? last.average : null;
}

export const stateAt = ({ before, changes }: MomentState, moment: number): string | null =>
  changes.filter((c) => Date.parse(c.at) <= moment).at(-1)?.value ?? before;

export const modeAt = ({ before, changes }: NonNullable<MomentsDay['mode']>, moment: number): HouseMode | null =>
  changes.filter((c) => Date.parse(c.at) <= moment).at(-1)?.to ?? before;

/** Tout ce qui s'est passé ce jour-là, dans l'ordre. */
export function linesOf(day: MomentsDay, wordsOf: (device: string) => Vocabulary, kindsOf: (device: string) => ElementKind[]): MomentLine[] {
  const devices = new Map(day.devices.map((d) => [d.id, d]));
  const say = (event: DeviceEvent) =>
    describe(event, wordsOf(event.deviceId), { elements: devices.get(event.deviceId)?.elements ?? [], kinds: kindsOf(event.deviceId) });
  const join = (...parts: (string | null | undefined)[]) => parts.filter(Boolean).join(' · ');

  const lines: MomentLine[] = [
    ...day.events.map((event) => {
      const { text, detail, icon, alert, color } = say(event);
      return { key: event.id, at: Date.parse(event.at), icon, title: text, detail: join(event.deviceName, detail), alert, color };
    }),
    ...day.commands.map(({ event, by, scheduled }) => {
      const { text, detail, icon, alert, color, status } = say(event);
      const who = by && (scheduled ? t('programmée par {{name}}', { name: by }) : t('par {{name}}', { name: by }));
      return { key: event.id, at: Date.parse(event.at), icon, title: text, detail: join(event.deviceName, who, status, detail), alert, color };
    }),
    ...day.states.flatMap((state) => state.changes.map((change) => ({
      key: `${state.deviceId}/${state.element}/${state.signal}/${change.at}`, at: Date.parse(change.at), icon: stateIcon(state),
      title: t('{{name}} : {{value}}', { name: state.name, value: stateValue(state, change.value, wordsOf(state.deviceId)) }),
      detail: '', alert: false,
    }))),
    ...day.alerts.map((alert) => {
      const outage = alert.outage ?? null;
      const end = outage ? outage.endedAt : alert.closedAt;
      const what = outage ? join(outageTitle(outage, alert.placeName), outageCause(outage)) : join(alertSubject(alert), alertText(alert, wordsOf(alert.deviceId)));
      return {
        key: alert.id, at: Date.parse(alert.openedAt), icon: 'bi-bell', title: t('Alerte « {{name}} »', { name: alert.ruleName }),
        // Finie un autre jour, son heure seule tromperait.
        detail: join(what, end && dayAround(Date.parse(end)).from === dayAround(Date.parse(alert.openedAt)).from ? t('terminée à {{time}}', { time: clock(end) }) : null),
        alert: true,
      };
    }),
    ...day.runs.map((run) => ({
      key: `${run.scenarioId}/${run.at}/${run.back}`, at: Date.parse(run.at), icon: 'bi-diagram-2',
      title: t('Automatisme « {{name}} »', { name: run.name }),
      detail: join(run.back ? t('la suite') : null, run.result === 'failed' ? t("n'a pas abouti") : run.result === 'stopped' ? t('arrêté') : null),
      alert: run.result === 'failed',
    })),
    ...(day.mode?.changes ?? []).map((change) => ({
      key: `mode/${change.at}`, at: Date.parse(change.at), icon: modeOf(change.to).icon,
      title: t('Mode de la maison : {{name}}', { name: modeName(change.to) }), detail: originText(change.origin, change.by), alert: false,
    })),
  ];
  return lines.sort((a, b) => a.at - b.at);
}

const minuteOf = (at: number): number => Math.floor(at / minuteMs);

/** Le repère d'avant ou d'après, dans une autre minute que celle choisie. */
export function nextLine(lines: MomentLine[], moment: number, way: -1 | 1): MomentLine | undefined {
  const here = minuteOf(moment);
  return way > 0 ? lines.find((l) => minuteOf(l.at) > here) : lines.filter((l) => minuteOf(l.at) < here).at(-1);
}
