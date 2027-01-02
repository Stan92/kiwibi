import { Order, Values, canPrepare } from './catalog';
import { Schedule } from './schedules';
import { elementKey } from './elements';
import { dateFormat } from './locale';
import { t } from './translation';

/**
 * Les commandes à durée limitée : « allume la lampe pendant une heure ». Kiwibi remet ensuite la valeur d'avant, sauf
 * si quelqu'un a changé le réglage entre-temps. Les mêmes règles que le serveur (Timed.cs).
 */

/** Un réglage dont la carte dit la valeur : sans elle, Kiwibi ne saurait pas quoi remettre. */
export const canTime = (order: Order): boolean =>
  canPrepare(order) && !order.manual && order.parameters.length > 0
  && order.parameters.every((p) => p.kind === 'switch' || p.kind === 'number' || p.kind === 'choice' || p.kind === 'color');

/** Les durées proposées, en minutes. */
export const durations = [5, 15, 30, 60, 120, 240, 480];
export const maxMinutes = 24 * 60;

/** « 5 min », « 1 h », « 1 h 30 ». */
export function durationText(minutes: number): string {
  const hours = Math.floor(minutes / 60);
  const rest = minutes % 60;
  if (!hours) return `${rest} min`;
  return rest ? `${hours} h ${String(rest).padStart(2, '0')}` : `${hours} h`;
}

/** La fin prévue d'une durée sur ce réglage (et cette ampoule), s'il y en a une. */
export const endOf = (ends: Schedule[], code: string, element: string | null = null): Schedule | null =>
  ends.find((s) => s.type === code && (s.data[elementKey] ?? null) === element) ?? null;

/** Les fins à venir, parmi ce qui est programmé pour un appareil. */
export const pendingEnds = (schedules: Schedule[]): Schedule[] => schedules.filter((s) => s.undoes && (s.nextAt || s.waiting));

const hour = dateFormat({ hour: '2-digit', minute: '2-digit' });
const dayHour = dateFormat({ weekday: 'long', hour: '2-digit', minute: '2-digit' });

/** « jusqu'à 18:40 », ou « jusqu'à demain 07:30 » : le jour n'est dit que s'il n'est pas aujourd'hui. */
export function untilText(at: string, now = new Date()): string {
  const end = new Date(at);
  return t('jusqu\'à {{time}}', { time: end.toDateString() === now.toDateString() ? hour().format(end) : dayHour().format(end) });
}

/**
 * Les valeurs de départ d'une durée : l'autre valeur d'une bascule ou d'un choix à deux (« allumer pendant… »
 * d'une lampe éteinte), sinon les valeurs en vigueur. Null si la carte ne les dit pas : rien ne pourrait être remis.
 */
export function timedStart(order: Order, current: Values | null): Values | null {
  if (!current || order.parameters.some((p) => current[p.code] === undefined)) return null;
  const [only] = order.parameters;
  if (order.parameters.length === 1 && only.kind === 'switch') return { [only.code]: current[only.code] === 'on' ? 'off' : 'on' };
  const other = only.kind === 'choice' && only.choices.length === 2 ? only.choices.find((c) => c.code !== current[only.code]) : null;
  if (order.parameters.length === 1 && other) return { [only.code]: other.code };
  return { ...current };
}

