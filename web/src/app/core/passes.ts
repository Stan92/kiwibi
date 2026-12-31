import { locale } from './locale';
import { mark, t } from './translation';
import type { WallButtonView, WallSceneView, WallWidget } from './walls';

/** Où en est un accès de passage ; même liste que PassPhase du serveur. */
export type PassPhase = 'upcoming' | 'open' | 'closed' | 'ended';

/** Un accès de passage, tel que la page « Utilisateurs » le montre. */
export interface Pass {
  id: string;
  name: string;
  /** Null : le lieu a été supprimé. */
  placeName: string | null;
  /** Ce qui est confié, en mots. */
  things: string[];
  phase: PassPhase;
  startsAt: string;
  endsAt: string;
  /** « 08:00 » ; null, comme hourTo : à toute heure. */
  hourFrom: string | null;
  hourTo: string | null;
  /** Un téléphone l'a ouvert. */
  linked: boolean;
  lastSeenAt: string | null;
  commands: number;
}

export interface PassSettings {
  name: string;
  placeId: string;
  things: WallWidget[];
  startsAt: string;
  endsAt: string;
  hourFrom: string | null;
  hourTo: string | null;
  timeZone: string;
}

/** Le lien d'un accès : montré une fois. */
export interface PassLink {
  id: string;
  code: string;
}

export interface GuestValue {
  index: number;
  deviceId: string;
  deviceName: string;
  metric: string;
  online: boolean;
  value: number | null;
  at: string | null;
}

/** Ce que voit l'invité : « GET /api/pass ». Hors de ses heures, tout est vide. */
export interface GuestPage {
  name: string;
  /** Le prénom de qui lui a donné l'accès. */
  host: string;
  placeName: string | null;
  phase: PassPhase;
  startsAt: string;
  endsAt: string;
  hourFrom: string | null;
  hourTo: string | null;
  buttons: WallButtonView[];
  scenes: WallSceneView[];
  values: GuestValue[];
}

/** Comme PassRules du serveur. */
export const MAX_THINGS = 12;
export const MAX_DAYS = 30;

/** L'adresse à envoyer : le code reste après « # », il ne part jamais dans une demande au serveur. */
export const passAddress = (code: string, origin = location.origin): string => `${origin}/pass#${code}`;

export type PassLength = 'day' | 'week' | 'dates';
export const lengths: { code: PassLength; name: string }[] = [
  { code: 'day', name: mark('1 jour') }, { code: 'week', name: mark('1 semaine') }, { code: 'dates', name: mark('Des dates…') },
];

/** La fin d'un accès qui commence maintenant : le même moment, un jour ou une semaine plus tard. */
export function endOf(length: 'day' | 'week', now: Date): Date {
  const end = new Date(now);
  end.setDate(end.getDate() + (length === 'day' ? 1 : 7));
  end.setSeconds(0, 0);
  return end;
}

/** « jeudi 7 janvier à 20:00 ». */
export const longMoment = (date: string | Date): string => {
  const at = new Date(date);
  return t('{{day}} à {{time}}', {
    day: at.toLocaleDateString(locale(), { weekday: 'long', day: 'numeric', month: 'long' }),
    time: at.toLocaleTimeString(locale(), { hour: '2-digit', minute: '2-digit' }),
  });
};

/** « de 08:00 à 20:00 », à la façon de la langue ; vide sans heures. */
export function hoursText(from: string | null, to: string | null): string {
  if (!from || !to) return '';
  const say = (time: string) => new Date(`2000-01-01T${time}`).toLocaleTimeString(locale(), { hour: '2-digit', minute: '2-digit' });
  return t('de {{from}} à {{to}}', { from: say(from), to: say(to) });
}

/** Quand il vaut : « jusqu'au jeudi 7 janvier à 20:00, de 08:00 à 20:00 ». */
export function periodText(pass: Pick<Pass, 'phase' | 'startsAt' | 'endsAt' | 'hourFrom' | 'hourTo'>): string {
  const when = pass.phase === 'ended' ? t('Terminé {{when}}', { when: longMoment(pass.endsAt) })
    : pass.phase === 'upcoming' ? t('Du {{from}} au {{to}}', { from: longMoment(pass.startsAt), to: longMoment(pass.endsAt) })
      : t("Jusqu'au {{when}}", { when: longMoment(pass.endsAt) });
  const hours = pass.phase === 'ended' ? '' : hoursText(pass.hourFrom, pass.hourTo);
  return hours ? `${when}, ${hours}` : when;
}
