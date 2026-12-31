import { dateFormat } from './locale';
import { sunHour } from './sun';
import { t } from './translation';

/** Un lieu dont les scénarios et les commandes programmées sont en pause. */
export interface Pause {
  placeId: string;
  placeName: string;
  until: string;
  /** Null : cette personne n'existe plus. */
  by: string | null;
}

/** Une même pause, demandée d'un coup pour un ou plusieurs lieux. */
export interface PauseGroup {
  until: string;
  by: string | null;
  places: { id: string; name: string }[];
}

export function groupPauses(pauses: Pause[]): PauseGroup[] {
  const groups = new Map<string, PauseGroup>();
  for (const { placeId, placeName, until, by } of pauses) {
    const key = `${until} ${by}`;
    const group = groups.get(key) ?? { until, by, places: [] };
    group.places.push({ id: placeId, name: placeName });
    groups.set(key, group);
  }
  return [...groups.values()].sort((a, b) => Date.parse(a.until) - Date.parse(b.until));
}

const daysBetween = (from: Date, to: Date): number =>
  Math.round((new Date(to).setHours(0, 0, 0, 0) - new Date(from).setHours(0, 0, 0, 0)) / 86_400_000);

const day = dateFormat({ weekday: 'long', day: 'numeric', month: 'long' });

/** « En pause jusqu'à 19:05 », « … jusqu'à demain, 07:00 », « … jusqu'au mercredi 6 janvier, 07:00 ». */
export function pauseText(until: Date, now: Date): string {
  const [ahead, time] = [daysBetween(now, until), sunHour().format(until)];
  if (ahead <= 0) return t("En pause jusqu'à {{time}}", { time });
  if (ahead === 1) return t("En pause jusqu'à demain, {{time}}", { time });
  return t("En pause jusqu'au {{day}}, {{time}}", { day: day().format(until), time });
}

/** 7 heures du matin : ce matin encore si la nuit n'est pas finie, demain sinon. */
export function nextMorning(now: Date): Date {
  return new Date(now.getFullYear(), now.getMonth(), now.getDate() + (now.getHours() < 5 ? 0 : 1), 7);
}
