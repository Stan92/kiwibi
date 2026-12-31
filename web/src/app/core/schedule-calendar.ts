import { Schedule, nothingText } from './schedules';
import { t } from './translation';

/** Une fois dans le calendrier, telle que le serveur la donne. */
export interface CalendarTime {
  scheduleId: string;
  at: string;
  state: CalendarState;
  error: string | null;
  /** Une autre programmation du même réglage, à la même minute, avec d'autres valeurs. */
  conflictWith: string | null;
}

export type CalendarState =
  'coming' | 'skip' | 'waiting' | 'sent' | 'done' | 'failed' | 'offline' | 'missed' | 'refused' | 'skipped' | 'paused' | 'held' | 'nothing';

export interface ScheduleCalendar {
  schedules: Schedule[];
  times: CalendarTime[];
}

export type CalendarView = 'day' | 'week' | 'month';

/** Minuit de ce jour, à l'heure du navigateur. */
export function startOfDay(date: Date): Date {
  return new Date(date.getFullYear(), date.getMonth(), date.getDate());
}

export function addDays(date: Date, days: number): Date {
  return new Date(date.getFullYear(), date.getMonth(), date.getDate() + days);
}

/** Le lundi de sa semaine. */
export function startOfWeek(date: Date): Date {
  const day = startOfDay(date);
  return addDays(day, -((day.getDay() + 6) % 7));
}

/** La période lue au serveur : le jour, la semaine du lundi au dimanche, ou les six semaines qui montrent le mois. */
export function periodOf(view: CalendarView, anchor: Date): { from: Date; to: Date; days: Date[] } {
  const from = view === 'day' ? startOfDay(anchor)
    : view === 'week' ? startOfWeek(anchor)
      : startOfWeek(new Date(anchor.getFullYear(), anchor.getMonth(), 1));
  const count = view === 'day' ? 1 : view === 'week' ? 7 : 42;
  const days = Array.from({ length: count }, (_, i) => addDays(from, i));
  return { from, to: addDays(from, count), days };
}

/** Le jour d'avant ou d'après, la semaine, le mois. */
export function move(view: CalendarView, anchor: Date, step: 1 | -1): Date {
  if (view === 'day') return addDays(anchor, step);
  if (view === 'week') return addDays(anchor, 7 * step);
  return new Date(anchor.getFullYear(), anchor.getMonth() + step, 1);
}

/** « 2026-12-24 » à l'heure du navigateur : la clé d'une case. */
export function dayKey(date: Date): string {
  const pad = (n: number) => `${n}`.padStart(2, '0');
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
}

/** Les bandes d'une journée, dans l'ordre des heures : la nuit d'après minuit vient en premier. */
export const dayParts = ['night', 'morning', 'afternoon', 'evening'] as const;
export type DayPart = (typeof dayParts)[number];

export function partOf(date: Date): DayPart {
  const hour = date.getHours();
  return hour < 5 ? 'night' : hour < 12 ? 'morning' : hour < 18 ? 'afternoon' : 'evening';
}

/** Ce qu'il en a été, ou ce qui est prévu, en quelques mots. */
export function stateText(time: Pick<CalendarTime, 'state' | 'error'>): string {
  switch (time.state) {
    case 'coming': return t('Prévue');
    case 'skip': return t('Sera sautée');
    case 'waiting': return t('En attente de l\'appareil, hors ligne');
    case 'sent': return t('Envoyée, sans réponse pour l’instant');
    case 'done': return t('Faite');
    case 'failed': return time.error ? t('Non aboutie : {{error}}', { error: time.error }) : t('Non aboutie');
    case 'offline': return t('Pas envoyée : l\'appareil était hors ligne');
    case 'missed': return t('Pas envoyée : Kiwibi n\'a pas pu le faire à temps');
    case 'refused': return time.error ? t('Pas envoyée : {{error}}', { error: time.error }) : t('Pas envoyée');
    case 'skipped': return t('Sautée');
    case 'paused': return t('Suspendue');
    case 'held': return t('Pas envoyée : automatismes en pause');
    case 'nothing': return nothingText();
  }
}

/** La famille de couleur : faite, à surveiller, en échec, ou rien de particulier. */
export function stateTone(state: CalendarState): 'ok' | 'warn' | 'bad' | 'quiet' | 'plain' {
  switch (state) {
    case 'done': case 'nothing': return 'ok';
    case 'waiting': case 'offline': case 'missed': return 'warn';
    case 'failed': case 'refused': return 'bad';
    case 'skip': case 'skipped': case 'paused': case 'held': return 'quiet';
    default: return 'plain';
  }
}
