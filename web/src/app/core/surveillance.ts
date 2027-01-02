import { HouseMode, modeName } from './modes';
import { everyDay } from './schedules';
import { dateFormat } from './locale';
import { mark, t } from './translation';

/** Ce que fait une caméra quand le mode de la maison ne lui demande pas de surveiller. */
export type SurveillanceRest = 'watch' | 'pause' | 'hours';

/** « 12345 », « 07:30 », « 22:00 ». Une plage qui passe minuit est du jour où elle commence. */
export interface PauseSlot {
  days: string;
  from: string;
  to: string;
}

export interface SurveillanceRule {
  /** Dans ces modes, elle surveille toujours. */
  modes: HouseMode[];
  rest: SurveillanceRest;
  hours: PauseSlot[];
  leaveMinutes: number;
}

export interface Surveillance extends SurveillanceRule {
  /** En pause depuis ce moment ; null : elle surveille. */
  pausedSince: string | null;
  /** Quand elle changera d'elle-même ; null : pas avant que le mode change. */
  change: string | null;
  /** Le mode du lieu ; null : il ne s'en sert pas. */
  mode: HouseMode | null;
}

export const maxSlots = 6;
export const leaveChoices = [0, 2, 5, 10];
export const firstSlot: PauseSlot = { days: everyDay, from: '07:00', to: '22:00' };
export const dayNames = [mark('Lundi'), mark('Mardi'), mark('Mercredi'), mark('Jeudi'), mark('Vendredi'), mark('Samedi'), mark('Dimanche')];

const dayLength = 24 * 60;
const minutesOf = (time: string): number => +time.slice(0, 2) * 60 + +time.slice(3, 5);
/** Elle finit le lendemain ; deux heures égales font un jour entier. */
export const overnight = ({ from, to }: PauseSlot): boolean => minutesOf(to) <= minutesOf(from) && to !== '00:00';

/** Un morceau de pause d'une journée, en parts de ce jour (0 à 100). */
export interface PauseBand {
  left: number;
  width: number;
}

/** La semaine, du lundi au dimanche : les pauses de chaque jour, celles de la veille au soir comprises. */
export function pauseBands(slots: readonly PauseSlot[]): PauseBand[][] {
  const week: [number, number][][] = dayNames.map(() => []);
  for (const { days, from, to } of slots) {
    if (!from || !to) continue;
    const [start, end] = [minutesOf(from), minutesOf(to)];
    for (const day of days) {
      const index = +day - 1;
      if (end > start) week[index].push([start, end]);
      else {
        week[index].push([start, dayLength]);
        if (end) week[(index + 1) % 7].push([0, end]);
      }
    }
  }
  return week.map((day) => {
    const joined: [number, number][] = [];
    for (const [start, end] of day.sort((a, b) => a[0] - b[0])) {
      const last = joined.at(-1);
      if (last && start <= last[1]) last[1] = Math.max(last[1], end);
      else joined.push([start, end]);
    }
    return joined.map(([start, end]) => ({ left: (start / dayLength) * 100, width: ((end - start) / dayLength) * 100 }));
  });
}

const hour = dateFormat({ hour: '2-digit', minute: '2-digit' });
const weekday = dateFormat({ weekday: 'long' });

/** « En pause jusqu'à 22:00 », « Surveille jusqu'à samedi, 09:00 ». */
export function surveillanceState({ pausedSince, change }: Surveillance, now: Date): string {
  if (!change) return pausedSince ? t('En pause') : t('@surveillance.watching');
  const at = new Date(change);
  const time = at.toDateString() === now.toDateString() ? hour().format(at) : `${weekday().format(at)}, ${hour().format(at)}`;
  return pausedSince ? t("En pause jusqu'à {{time}}", { time }) : t("Surveille jusqu'à {{time}}", { time });
}

/** Pourquoi, en une phrase. */
export function surveillanceReason({ pausedSince, mode, modes, rest }: Surveillance): string {
  if (mode && modes.includes(mode))
    return pausedSince ? t('Vous venez de partir : elle reprend dans un instant.') : t("Mode « {{mode}} » : elle surveille, quelle que soit l'heure.", { mode: modeName(mode) });
  if (rest === 'watch') return t('Elle surveille tout le temps.');
  if (rest === 'pause')
    return mode ? t("Ni mouvement ni personne n'est gardé tant que quelqu'un est là.") : t('Ce lieu ne se sert plus des modes : sans eux, elle surveille tout le temps.');
  if (!pausedSince) return t('Hors de ses heures de pause.');
  const kept = t("Ni mouvement ni personne n'est gardé.");
  return mode && modes.includes('away') ? `${kept} ${t('En mode « {{mode}} », elle surveillerait.', { mode: modeName('away') })}` : kept;
}
