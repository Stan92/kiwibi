import { delayText } from './alerts';
import { dateTime, time } from './format';
import { t } from './translation';

/** Une période sans mesure. */
export interface Gap {
  since: string;
  until: string;
  /** Elle dure encore. */
  ongoing: boolean;
  cause: 'unknown' | 'offline' | 'place' | 'power' | 'network' | 'kiwibi' | 'tooMany' | 'boxFull';
}

/** Ce qui manque à l'historique d'une grandeur. */
export interface Gaps {
  /** Faux : trop peu de mesures pour connaître son rythme. */
  judged: boolean;
  everySeconds: number | null;
  readings: number;
  /** Envois arrivés après coup. */
  late: number;
  /** Messages écartés : il en envoyait trop. */
  skipped: number;
  /** Envois que son boîtier a dû jeter : sa mémoire était pleine. */
  lost: number;
  /** En minutes, sur la durée demandée seulement. */
  missing: number;
  arriving: boolean;
  /** Tous les trous ; seuls les plus récents sont dans la liste. */
  count: number;
  gaps: Gap[];
  /** Combien de temps son boîtier garde ses mesures si Internet est coupé. Absent : elle n'a pas de boîtier. */
  keptSeconds?: number | null;
}

/** La phrase sous la courbe. Vide : Kiwibi ne connaît pas encore le rythme de l'appareil. */
export function gapsText(gaps: Gaps): string {
  if (gaps.arriving) return t('Des mesures en retard arrivent encore.');
  if (!gaps.judged) return '';
  return gaps.count ? t('Il manque {{delay}} de mesures.', { delay: delayText(gaps.missing) }) : t('Aucune mesure ne manque.');
}

/** « De 02:10 à 05:40 » ; avec les jours si la période n'est pas d'aujourd'hui. */
export function gapSpan(gap: Gap, now = Date.now()): string {
  const day = (date: string | number) => new Date(date).toDateString();
  const today = day(gap.since) === day(now);
  const from = today ? time(gap.since) : dateTime(gap.since);
  if (gap.ongoing) return t('Depuis {{from}}', { from });
  return t('De {{from}} à {{to}}', { from, to: day(gap.since) === day(gap.until) ? time(gap.until) : dateTime(gap.until) });
}

/** @param keeps L'appareil est une carte : il peut garder ses mesures et les envoyer à son retour. */
export function gapCause(gap: Gap, keeps: boolean): string {
  switch (gap.cause) {
    case 'offline':
      return gap.ongoing && keeps ? t("L'appareil est hors ligne. S'il garde ses mesures, elles arriveront à son retour.") : t("L'appareil était hors ligne.");
    case 'power': return t('Sans doute une coupure de courant dans ce lieu.');
    case 'network': return t("Sans doute une coupure d'Internet dans ce lieu.");
    case 'place': return t('Plusieurs appareils de ce lieu se sont tus en même temps.');
    case 'kiwibi': return t('La panne venait peut-être de Kiwibi.');
    case 'tooMany': return t("L'appareil envoyait trop de messages.");
    case 'boxFull': return t('La mémoire du boîtier était pleine : la coupure a duré trop longtemps.');
    default: return t('Kiwibi ne sait pas pourquoi.');
  }
}

/** « 7 jours », « 28 heures » : ce que garde un boîtier, arrondi vers le bas. */
export function keptText(seconds: number): string {
  const hours = Math.floor(seconds / 3600);
  const delay = hours >= 48 ? t('{{count}} jours', { count: Math.floor(hours / 24) }) : delayText(hours ? hours * 60 : Math.floor(seconds / 60));
  return t('Si Internet est coupé, ce boîtier garde {{delay}} de mesures.', { delay });
}

/** « Une mesure toutes les 30 secondes », arrondi : un rythme n'est jamais exact. */
export function everyText(seconds: number): string {
  if (seconds < 55) return t('Environ une mesure toutes les {{count}} secondes', { count: Math.max(1, seconds < 10 ? seconds : Math.round(seconds / 5) * 5) });
  const minutes = Math.round(seconds / 60);
  return minutes === 1 ? t('Environ une mesure par minute') : t('Environ une mesure toutes les {{delay}}', { delay: delayText(minutes) });
}
