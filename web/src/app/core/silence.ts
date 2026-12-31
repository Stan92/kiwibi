import { delayText } from './alerts';
import { dateFormat } from './locale';
import { comingText, localZone } from './schedules';
import { t } from './translation';

/** Quand et comment on attend un signe. La même heure de début et de fin : jour et nuit. */
export interface SilenceDraft {
  from: string;
  to: string;
  timeZone: string;
  /** Les clés des détecteurs et des portes qui comptent. */
  signs: string[];
  /** La personne qui vit là est au courant et d'accord. */
  consent?: boolean;
}

/** Une surveillance enregistrée : l'accord y est noté. */
export interface Silence extends SilenceDraft {
  consentBy: string;
  consentAt: string;
}

/** Un détecteur ou une porte qui peut donner un signe. */
export interface Sign {
  key: string;
  signal: string;
  deviceId: string;
  name: string;
  /** La carte qui le porte. */
  holder: string | null;
  online: boolean;
  /** Compte d'office : pas une carte que l'on porte ou que l'on déplace. */
  usual: boolean;
}

export interface PastSilences {
  /** En minutes. */
  longest: number;
  times: number;
  days: number;
}

/** De quoi commencer : la journée d'une personne, sans la nuit. */
export const firstSilence = (): SilenceDraft => ({ from: '08:00', to: '21:00', timeZone: localZone(), signs: [], consent: false });
export const firstSilenceMinutes = 240;
/** En heures. */
export const silenceSpans = [2, 4, 6, 8];

const minutesOf = (time: string): number => Number(time.slice(0, 2)) * 60 + Number(time.slice(3));

const clock = dateFormat({ hour: '2-digit', minute: '2-digit' });
/** « 21:00 », « 09:00 PM ». */
export const clockText = (time: string): string => clock().format(new Date(2000, 0, 1, 0, minutesOf(time)));

/** « 4 heures, entre 08:00 et 21:00 », « 4 heures, jour et nuit ». */
export function silenceText({ silence, minutes }: { silence?: SilenceDraft | null; minutes: number }): string {
  const delay = delayText(minutes);
  if (!silence?.from || !silence.to) return t('Aucun signe pendant {{delay}}', { delay });
  return silence.from === silence.to
    ? t('Aucun signe pendant {{delay}}, jour et nuit', { delay })
    : t('Aucun signe pendant {{delay}}, entre {{from}} et {{to}}', { delay, from: clockText(silence.from), to: clockText(silence.to) });
}

/** Le matin, le décompte part du début des heures surveillées : l'heure la plus tôt d'un message. Null : jour et nuit, ou jamais. */
export function earliest({ from, to }: SilenceDraft, minutes: number): string | null {
  if (!from || !to || from === to) return null;
  const span = (minutesOf(to) - minutesOf(from) + 1440) % 1440;
  if (minutes >= span) return null;
  const at = (minutesOf(from) + minutes) % 1440;
  return `${String(Math.floor(at / 60)).padStart(2, '0')}:${String(at % 60).padStart(2, '0')}`;
}

/** « Ces 14 derniers jours, le plus long silence a duré 3 h 10. Cette règle n'aurait jamais prévenu. » */
export function pastSilencesText({ longest, times, days }: PastSilences): string {
  const lasted = t('Ces {{days}} derniers jours, le plus long silence aux heures surveillées a duré {{delay}}.', { days, delay: delayText(longest) });
  return `${lasted} ${times === 0 ? t("Cette règle n'aurait jamais prévenu.") : times === 1 ? t('Cette règle aurait prévenu une fois.') : t('Cette règle aurait prévenu {{count}} fois.', { count: times })}`;
}

/** Encore absente ? Une date passée ne dit plus rien. */
export const isAway = (until: string | null | undefined, now: Date): boolean => !!until && Date.parse(until) > now.getTime();

/** « Demain à 07:00 », dit à côté de « Personne à la maison ». */
export const awayText = (until: string, now: Date): string => t('Personne à la maison. Retour : {{when}}', { when: comingText(new Date(until), now) });

/** « Ce soir » : 19 h, s'il est encore temps. */
export function thisEvening(now: Date): Date | null {
  const at = new Date(now.getFullYear(), now.getMonth(), now.getDate(), 19);
  return at.getTime() - now.getTime() >= 3_600_000 ? at : null;
}
