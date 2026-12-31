import { HttpClient, httpResource } from '@angular/common/http';
import { Injectable, computed, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { latest } from './latest';
import { dateFormat, locale } from './locale';
import { refreshOnChange, reloader } from './refresh';
import { SceneResult } from './scenes';
import { Session } from './session';
import { sunHour } from './sun';
import { mark, t } from './translation';

export type HouseMode = 'present' | 'away' | 'night' | 'vacation';

/** Entrer dans un mode, en un lieu : ce que fait une étape d'un scénario. */
export interface ModeTarget {
  placeId: string;
  mode: HouseMode;
}

/** « Absent ou Vacances ». */
export const modeNames = (codes: readonly HouseMode[]): string =>
  new Intl.ListFormat(locale(), { type: 'disjunction' }).format(houseModes.filter((one) => codes.includes(one.code)).map((one) => t(one.name)));

/** Les quatre modes, toujours dans cet ordre. `name` et `text` sont des clés : à traduire là où elles s'affichent. */
export const houseModes: { code: HouseMode; name: string; icon: string; tone: string; text: string }[] = [
  { code: 'present', name: mark('Présent'), icon: 'bi-house-heart', tone: 'temperature', text: mark('Le mode de tous les jours') },
  { code: 'away', name: mark('Absent'), icon: 'bi-door-closed', tone: 'other', text: mark('Personne à la maison pour quelques heures') },
  { code: 'night', name: mark('Nuit'), icon: 'bi-moon-stars', tone: 'gateway', text: mark('Tout le monde dort') },
  { code: 'vacation', name: mark('Vacances'), icon: 'bi-suitcase', tone: 'camera', text: mark('Personne à la maison pour plusieurs jours') },
];

export const modeOf = (code: HouseMode) => houseModes.find((one) => one.code === code)!;
export const modeName = (code: HouseMode): string => t(modeOf(code).name);
/** Personne n'est censé être là : ce mode peut se terminer à une date. */
export const isEmpty = (mode: HouseMode): boolean => mode === 'away' || mode === 'vacation';

export interface ModeSettings {
  enabled: boolean;
  /** « 23:00 » ; null, comme nightTo : jamais tout seul. */
  nightFrom: string | null;
  nightTo: string | null;
  timeZone: string | null;
  /** L'ambiance lancée en entrant dans un mode. */
  scenes: Partial<Record<HouseMode, string>>;
  forAssistant: boolean;
}

/** Le mode d'un lieu. Un lieu qui ne s'en sert pas n'est connu que des administrateurs. */
export interface PlaceMode {
  placeId: string;
  placeName: string;
  enabled: boolean;
  mode: HouseMode;
  since: string | null;
  until: string | null;
  origin: ModeOrigin | null;
  by: string | null;
  /** Pour les administrateurs seulement. */
  settings: ModeSettings | null;
}

export type ModeOrigin = 'person' | 'hours' | 'end' | 'scenario';

/** Ce qu'un changement ferait maintenant. */
export interface ModePreview {
  scene: string | null;
  changes: string[];
  missed: string[];
  starting: string[];
  stopping: string[];
  waiting: string[];
  resuming: string[];
}

export interface ModeChange {
  at: string;
  from: HouseMode;
  to: HouseMode;
  origin: ModeOrigin;
  by: string | null;
}

const day = dateFormat({ weekday: 'long', day: 'numeric', month: 'long' });
const sameDay = (a: Date, b: Date): boolean => a.toDateString() === b.toDateString();

/** « Depuis 12:05 · par Camille », « Jusqu'au samedi 9 janvier, 18:00 ». */
export function modeDetail({ since, until, origin, by }: PlaceMode, now: Date): string {
  const [start, end] = [since && new Date(since), until && new Date(until)];
  const say = (date: Date) => ({ day: day().format(date), time: sunHour().format(date) });
  return [
    start ? sameDay(start, now) ? t('Depuis {{time}}', say(start)) : t('Depuis le {{day}}, {{time}}', say(start)) : '',
    // Le tout premier « Présent » n'a pas été choisi.
    origin ? originText(origin, by) : '',
    end ? sameDay(end, now) ? t("Jusqu'à {{time}}", say(end)) : t("Jusqu'au {{day}}, {{time}}", say(end)) : '',
  ].filter(Boolean).join(' · ');
}

/** Qui ou quoi a changé le mode. */
export function originText(origin: ModeOrigin, by: string | null): string {
  switch (origin) {
    case 'hours': return t("à l'heure prévue");
    case 'end': return t('à la date de retour');
    case 'scenario': return t('par un automatisme');
    default: return by ? t('par {{name}}', { name: by }) : t('par une personne partie');
  }
}

/** Le mode de chaque lieu visible. Rien pour un collaborateur de Kiwibi : cela dirait si la maison est vide. */
@Injectable({ providedIn: 'root' })
export class Modes {
  private readonly http = inject(HttpClient);
  private readonly session = inject(Session);
  private readonly resource = httpResource<PlaceMode[]>(() => (this.session.profile() && !this.session.assistance?.() ? { url: '/api/modes' } : undefined));
  /** Null tant que rien n'est arrivé. */
  readonly all = latest(this.resource, this.session.profile);
  readonly failed = computed(() => !!this.resource.error());
  readonly reload = reloader(this.resource);
  /** Les lieux qui s'en servent. */
  readonly used = computed(() => (this.all() ?? []).filter((one) => one.enabled));
  /** Le nom d'un lieu qui s'en sert. */
  readonly nameOf = (place: string): string | undefined => this.used().find((one) => one.placeId === place)?.placeName;
  readonly uses = (place: string | null | undefined): boolean => this.used().some((one) => one.placeId === place);

  constructor() {
    refreshOnChange(this.reload, 1000);
  }

  preview(place: string, mode: HouseMode): Promise<ModePreview> {
    return firstValueFrom(this.http.get<ModePreview>(`/api/modes/${place}/preview`, { params: { mode } }));
  }

  /** « scene » : l'ambiance lancée avec lui, et ce qu'elle a donné. */
  async change(place: string, mode: HouseMode, until: Date | null): Promise<{ run: SceneResult | null; scene: string | null }> {
    const done = await firstValueFrom(this.http.post<{ run: SceneResult | null; scene: string | null }>(`/api/modes/${place}`, { mode, until: until?.toISOString() ?? null }));
    this.reload();
    return done;
  }

  async save(place: string, settings: ModeSettings): Promise<void> {
    await firstValueFrom(this.http.put(`/api/modes/${place}/settings`, settings));
    this.reload();
  }
}
