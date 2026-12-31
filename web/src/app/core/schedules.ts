import { delayText } from './alerts';
import { weekDays } from './catalog';
import { Person } from './models';
import { RoomTarget } from './rooms';
import { dateFormat } from './locale';
import { SunEvent, SunTime, maxSunOffset } from './sun';
import { t } from './translation';

/** Quand une commande part : un jour donné, ou certains jours de la semaine (« 12345 » : du lundi au vendredi). */
export interface Timetable {
  date: string | null;
  days: string;
  /** Sans effet quand elle suit le soleil. */
  time: string;
  timeZone: string;
  /** Au lever ou au coucher du soleil, tant de minutes après (avant, si c'est négatif). */
  sun?: SunEvent | null;
  sunOffset?: number;
}

/** Une commande programmée. */
export interface Schedule extends Timetable {
  id: string;
  /** Null : elle vise les lumières de « room », ou lance l'ambiance « scene ». */
  deviceId: string | null;
  room?: RoomTarget | null;
  scene?: string | null;
  type: string;
  data: Record<string, string>;
  enabled: boolean;
  /** Null : suspendue, ou terminée. */
  nextAt: string | null;
  /** L'heure est passée, et Kiwibi attend que la carte revienne. */
  waiting: boolean;
  lastAt: string | null;
  lastResult: 'sent' | 'done' | 'failed' | 'offline' | 'missed' | 'refused' | 'skipped' | 'held' | 'nothing' | null;
  /** La prochaine fois qui sera sautée, si on l'a demandé. */
  skipAt?: string | null;
  lastError: string | null;
  author: Person | null;
  /**
   * La fin d'une commande donnée pour une durée : les valeurs qu'elle a mises. « data » est alors la valeur d'avant,
   * remise seulement si personne n'a changé le réglage entre-temps. Null : une programmation ordinaire.
   */
  undoes: Record<string, string> | null;
}

export const everyDay = '1234567';
export const localZone = (): string => Intl.DateTimeFormat().resolvedOptions().timeZone;

const hour = dateFormat({ hour: '2-digit', minute: '2-digit' });
const nearDay = dateFormat({ weekday: 'long', day: 'numeric', month: 'long' });

/** « Aujourd'hui à 22:30 », « Demain à 06:30 », « Vendredi 1 janvier à 08:00 ». */
export function comingText(at: Date, now: Date): string {
  const midnight = (date: Date) => new Date(date.getFullYear(), date.getMonth(), date.getDate()).getTime();
  const ahead = Math.round((midnight(at) - midnight(now)) / 86_400_000);
  const time = hour().format(at);
  if (ahead === 0) return t("Aujourd'hui à {{time}}", { time });
  if (ahead === 1) return t('Demain à {{time}}', { time });
  const name = nearDay().format(at);
  return t('{{days}} à {{time}}', { days: name.charAt(0).toUpperCase() + name.slice(1), time });
}

const day = dateFormat({ weekday: 'long', day: 'numeric', month: 'long', year: 'numeric', timeZone: 'UTC' });

/** « au coucher du soleil », « 15 minutes avant le lever du soleil ». */
export function sunText({ event, offset }: SunTime): string {
  const delay = delayText(Math.abs(offset));
  if (event === 'rise') return !offset ? t('au lever du soleil') : offset < 0 ? t('{{delay}} avant le lever du soleil', { delay }) : t('{{delay}} après le lever du soleil', { delay });
  return !offset ? t('au coucher du soleil') : offset < 0 ? t('{{delay}} avant le coucher du soleil', { delay }) : t('{{delay}} après le coucher du soleil', { delay });
}

/** Les décalages à choisir autour du lever ou du coucher. Celui de l'assistant ou de l'API peut être entre deux : il s'y ajoute. */
export function offsetChoices(current: number): { minutes: number; name: string }[] {
  const usual = [-maxSunOffset, -90, -60, -45, -30, -15, 0, 15, 30, 45, 60, 90, maxSunOffset];
  return [...new Set([...usual, current])].sort((a, b) => a - b).map((minutes) => ({ minutes, name: !minutes ? t('Au moment même')
    : minutes < 0 ? t('{{delay}} avant', { delay: delayText(-minutes) }) : t('{{delay}} après', { delay: delayText(minutes) }) }));
}

/** « Tous les jours à 22:00 », « lun, mar à 07:30 », « jeudi 24 décembre 2026 à 18:00 ». Le fuseau n'est dit que s'il surprendrait. */
export function timetableText({ date, days, time, timeZone, sun, sunOffset }: Timetable, zone = localZone()): string {
  const when = date ? day().format(new Date(`${date}T00:00Z`))
    : days === everyDay ? t('Tous les jours') : [...days].map((d) => t(weekDays[+d - 1])).join(', ');
  return (sun ? `${when}, ${sunText({ event: sun, offset: sunOffset ?? 0 })}` : t('{{days}} à {{time}}', { days: when, time })) + (timeZone === zone ? '' : ` (${timeZone})`);
}

/** Une pièce ou une ambiance déjà comme demandé, ou où il ne reste rien. */
export const nothingText = (): string => t("Rien à faire : tout était déjà comme demandé, ou il n'y a plus rien à commander");

/** Ce qu'il en a été la dernière fois. Null si elle n'est jamais partie. */
export function resultText({ waiting, lastResult, lastError }: Pick<Schedule, 'waiting' | 'lastResult' | 'lastError'>): string | null {
  if (waiting) return t('En attente de l\'appareil, hors ligne');
  switch (lastResult) {
    case 'sent': return t('Envoyée, sans réponse pour l’instant');
    case 'done': return t('Faite');
    case 'failed': return lastError ? t('Non aboutie : {{error}}', { error: lastError }) : t('Non aboutie');
    case 'offline': return t('Pas envoyée : l\'appareil était hors ligne');
    case 'missed': return t('Pas envoyée : Kiwibi n\'a pas pu le faire à temps');
    case 'refused': return lastError ? t('Pas envoyée : {{error}}', { error: lastError }) : t('Pas envoyée');
    case 'skipped': return t('Sautée');
    case 'held': return t('Pas envoyée : automatismes en pause');
    case 'nothing': return nothingText();
    default: return null;
  }
}
