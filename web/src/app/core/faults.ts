import { durationText } from './timed';
import { mark, t } from './translation';

/** Même liste que FaultKind du serveur. */
export type FaultKind = 'offline' | 'missing' | 'chatty' | 'restart' | 'command' | 'battery';

/** Un appareil en panne. « what » et « why » sont écrits par le serveur, dans la langue de la page. */
export interface FaultDevice {
  deviceId: string;
  name: string;
  /** L'objet derrière la carte. */
  element: string | null;
  placeId: string;
  placeName: string;
  what: string;
  since: string;
  endedAt: string | null;
}

/** Une ligne du journal : une panne, ou celles d'un même lieu commencées ensemble. */
export interface Fault {
  id: string;
  kind: FaultKind;
  cause: string;
  /** Null : sans objet, une batterie se vide. */
  why: string | null;
  since: string;
  /** Null : elle dure. */
  endedAt: string | null;
  /** Elle n'a pas de durée : un redémarrage, une commande. */
  instant: boolean;
  steps: string[];
  /** La combientième fois en 7 jours. */
  times: number;
  devices: FaultDevice[];
}

/** Ce que montre « Matériel en défaut ». */
export interface FaultSummary {
  count: number;
  first: Fault[];
}

/** Chaque sorte, dans l'ordre du filtre. */
export const faultKinds: { code: FaultKind; name: string; icon: string }[] = [
  { code: 'offline', name: mark('Hors ligne'), icon: 'bi-wifi-off' },
  { code: 'missing', name: mark('Mesures manquantes'), icon: 'bi-graph-down' },
  { code: 'battery', name: mark('Batterie presque vide'), icon: 'bi-battery' },
  { code: 'restart', name: mark('Redémarrage imprévu'), icon: 'bi-arrow-clockwise' },
  { code: 'command', name: mark('Commande sans succès'), icon: 'bi-x-circle' },
  { code: 'chatty', name: mark('Trop de messages'), icon: 'bi-chat-dots' },
];
export const faultIcon = (kind: FaultKind): string => faultKinds.find((k) => k.code === kind)?.icon ?? 'bi-exclamation-triangle';

/** « 45 min », « 2 h 10 », « 3 jours ». Moins d'une minute compte pour une. */
export function lasted(from: string, to: string | number): string {
  const minutes = Math.max(1, Math.round((new Date(to).getTime() - Date.parse(from)) / 60_000));
  const days = Math.round(minutes / 1440);
  return minutes < 2880 ? durationText(minutes) : t('{{count}} jours', { count: days });
}

/** « Cave », « Passerelle · Lampe du salon », ou « 3 appareils » pour une panne commune. */
export const faultName = ({ devices }: Fault): string =>
  devices.length > 1 ? t('{{count}} appareils', { count: devices.length }) : nameOf(devices[0]);
export const nameOf = (one: FaultDevice): string => [one.name, one.element].filter(Boolean).join(' · ');

/** Les pannes, jour par jour, à l'heure de ce navigateur ; l'ordre est gardé. */
export function byDay(faults: Fault[]): { day: string; faults: Fault[] }[] {
  const days: { day: string; faults: Fault[] }[] = [];
  for (const fault of faults) {
    const day = new Date(fault.since).toDateString();
    if (days.at(-1)?.day === day) days.at(-1)!.faults.push(fault);
    else days.push({ day, faults: [fault] });
  }
  return days;
}
