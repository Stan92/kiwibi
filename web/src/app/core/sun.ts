import { dateFormat } from './locale';

/** Le soleil d'un jour en un lieu. Null : il ne se lève pas, ne se couche pas, ou la nuit ne tombe pas. */
export interface SunDay {
  day: string;
  /** La fin de la nuit, puis son début : la clarté dure un peu avant le lever et après le coucher. */
  dawn: string | null;
  rise: string | null;
  set: string | null;
  dusk: string | null;
}

export type SunEvent = 'rise' | 'set';

/** Au lever ou au coucher : tant de minutes après, ou avant si c'est négatif. */
export interface SunTime {
  event: SunEvent;
  offset: number;
}

export const maxSunOffset = 120;

/** Les trois prochaines fois : un jour donné, ou certains jours de la semaine (« 12345 »). */
export function nextSunTimes(sun: SunDay[], { event, offset }: SunTime, on: { date: string | null; days: string }, now = new Date()): Date[] {
  return sun
    .filter(({ day }) => (on.date ? day === on.date : on.days.includes(String(new Date(`${day}T00:00Z`).getUTCDay() || 7))))
    .flatMap((one) => (one[event] ? [new Date(new Date(one[event]).getTime() + offset * 60_000)] : []))
    .filter((at) => at > now)
    .slice(0, 3);
}

/** La nuit en cours, ou la prochaine. Null là où elle ne tombe pas. */
export function nextNight(sun: SunDay[], now = new Date()): { from: Date; to: Date } | null {
  const nights = sun.flatMap((one, i) => {
    const end = sun[i + 1]?.dawn;
    return one.dusk && end ? [{ from: new Date(one.dusk), to: new Date(end) }] : [];
  });
  // Avant l'aube, c'est la nuit d'hier qui dure : son début n'est pas dans la liste.
  return nights.find((night) => night.to > now) ?? null;
}

/** « mardi 16:47 » et « 16:47 ». */
export const sunMoment = dateFormat({ weekday: 'long', hour: '2-digit', minute: '2-digit' });
export const sunHour = dateFormat({ hour: '2-digit', minute: '2-digit' });
