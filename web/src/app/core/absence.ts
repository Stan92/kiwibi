import { Alert, Outage, alertSubject, alertText, delayText, outageCause, outageTitle } from './alerts';
import { Vocabulary } from './catalog';
import { dateTime, time } from './format';
import { t } from './translation';

/** Ce qui s'est passé pendant une longue absence, et ne demande plus rien. */
export interface Absence {
  from: string;
  to: string;
  outages: { placeName: string; outage: Outage }[];
  /** « times » : combien de fois cette règle a prévenu ; l'alerte est la dernière. */
  alerts: { alert: Alert; times: number }[];
  /** « scenario » : null pour une commande programmée. */
  failures: { id: string; scenario: string | null; target: string | null; at: string; times: number; error: string | null }[];
  events: { deviceId: string; deviceName: string; signal: string; at: string; times: number; alert: boolean }[];
  /** Ce qui ne tient pas dans la carte. */
  others: number;
}

export interface AbsenceLine {
  key: string;
  icon: string;
  title: string;
  detail: string;
  link: string[];
  params?: Record<string, string>;
}

/** « 14:02 », « hier, 14:02 », ou la date entière. */
export function pastText(date: string, now: number): string {
  const [then, today] = [new Date(date).setHours(0, 0, 0, 0), new Date(now)];
  if (then === today.setHours(0, 0, 0, 0)) return time(date);
  // Le jour d'avant, même quand l'heure change dans la nuit.
  return then === today.setDate(today.getDate() - 1) ? t('hier, {{time}}', { time: time(date) }) : dateTime(date);
}

const lasting = (from: string, to: string): string => delayText(Math.max(1, Math.round((Date.parse(to) - Date.parse(from)) / 60_000)));
const joined = (...parts: string[]): string => parts.filter(Boolean).join(' · ');

/** Combien de fois et quand : « 3 fois, la dernière : hier, 14:02 ». */
const often = (times: number, date: string): string => (times > 1 ? t('{{count}} fois, la dernière : {{date}}', { count: times, date }) : date);

/** Une ligne par sujet, la plus importante d'abord : l'ordre est celui du serveur. */
export function absenceLines(absence: Absence, words: (device: string) => Vocabulary, now: number): AbsenceLine[] {
  return [
    ...absence.outages.map(({ placeName, outage }) => ({
      key: outage.id, icon: 'bi-wifi-off', title: outageTitle(outage, placeName), link: ['/alerts'],
      detail: joined(pastText(outage.since, now), t('pendant {{delay}}', { delay: lasting(outage.since, outage.endedAt!) }), outageCause(outage)),
    })),
    ...absence.alerts.map(({ alert, times }) => ({
      key: alert.id, icon: 'bi-bell', title: joined(alertSubject(alert), alertText(alert, words(alert.deviceId))),
      link: ['/devices', alert.deviceId], params: { tab: 'alerts' },
      detail: joined(alert.kind === 'silence' ? '' : alert.placeName, often(times, pastText(alert.since, now)),
        // Un événement est un instant : sa durée ne voudrait rien dire.
        alert.kind === 'event' ? '' : t('pendant {{delay}}', { delay: lasting(alert.since, alert.closedAt!) })),
    })),
    ...absence.failures.map((one) => ({
      key: one.id, icon: 'bi-exclamation-circle', link: ['/automations'],
      title: one.scenario ? t("« {{name}} » n'a pas abouti", { name: one.scenario })
        : t("Une commande programmée pour « {{name}} » n'a pas abouti", { name: one.target ?? '?' }),
      detail: joined(often(one.times, pastText(one.at, now)), one.scenario ? (one.target ?? '') : '', one.error ?? ''),
    })),
    ...absence.events.map((one) => ({
      key: `${one.deviceId}/${one.signal}`, icon: one.alert ? 'bi-exclamation-triangle' : 'bi-broadcast',
      title: joined(one.deviceName, words(one.deviceId).name(one.signal)), detail: often(one.times, pastText(one.at, now)),
      link: ['/devices', one.deviceId], params: { tab: 'journal' },
    })),
  ];
}
