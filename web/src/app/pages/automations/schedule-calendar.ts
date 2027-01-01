import { HttpClient, httpResource } from '@angular/common/http';
import { NgTemplateOutlet } from '@angular/common';
import { Component, ElementRef, Injector, afterNextRender, computed, effect, inject, input, linkedSignal, signal, untracked, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { BsDatepickerDirective } from 'ngx-bootstrap/datepicker';
import { CalendarOptions, EventClickInfo, EventInput, FullCalendarComponent, FullCalendarModule } from '@fullcalendar/angular';
import dayGridPlugin from '@fullcalendar/angular/daygrid';
import french from '@fullcalendar/angular/locales/fr';
import classicTheme from '@fullcalendar/angular/themes/classic';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { Catalog, summary } from '../../core/catalog';
import { Clock } from '../../core/clock';
import { errorMessage } from '../../core/errors';
import { dateTime } from '../../core/format';
import { latest } from '../../core/latest';
import { dateFormat, language } from '../../core/locale';
import { Park } from '../../core/park';
import { refreshOnChange, reloader } from '../../core/refresh';
import {
  CalendarTime, CalendarView, DayPart, ScheduleCalendar, addDays, dayKey, dayParts, move, partOf, periodOf, startOfDay, startOfWeek, stateText, stateTone,
} from '../../core/schedule-calendar';
import { Rooms } from '../../core/rooms';
import { Names, ScenarioDevice, lightsOrder, orderIcon, sceneIcon, sceneOrder, stepText, targetText } from '../../core/scenarios';
import { Scenes, lookOf } from '../../core/scenes';
import { targetsOf } from '../../core/targets';
import { Schedule, localZone, timetableText } from '../../core/schedules';
import { Session } from '../../core/session';
import { SunDay, sunHour } from '../../core/sun';
import { Toasts } from '../../core/toasts';
import { mark, t } from '../../core/translation';
import { calendar, calendarLanguage, dayOf } from '../../shared/date-field';
import { Dialogs } from '../../shared/dialogs';
import { MenuAction, MoreMenu } from '../../shared/more-menu';
import { ScheduleDialog } from '../devices/schedule-dialog';

/** Une fois, prête à l'affichage. */
interface Shown {
  key: string;
  time: CalendarTime;
  schedule: Schedule;
  device: ScenarioDevice | undefined;
  placeId: string | undefined;
  at: Date;
  hour: string;
  /** La teinte de l'appareil, clé de $kinds (_colors.scss). */
  color: string;
  past: boolean;
  icon: string;
  name: string;
  what: string;
  state: string;
  tone: string;
  /** Le petit signe à côté de l'heure : faite, pas partie, au soleil. */
  mark: string;
  conflict: string | null;
}

const narrow = () => typeof window !== 'undefined' && window.matchMedia('(max-width: 767.98px)').matches;

const partNames: Record<DayPart, { name: string; icon: string }> = {
  night: { name: mark('Nuit'), icon: 'bi-moon-stars' },
  morning: { name: mark('Matin'), icon: 'bi-sunrise' },
  afternoon: { name: mark('Après-midi'), icon: 'bi-sun' },
  evening: { name: mark('Soir'), icon: 'bi-moon' },
};
const marks: Record<string, string> = {
  ok: 'bi-check-lg kb-cal-ok', warn: 'bi-exclamation-triangle-fill kb-cal-warn', bad: 'bi-exclamation-triangle-fill kb-cal-bad',
};

/**
 * Le calendrier des commandes programmées : ce qui va partir, et ce qu'il en a été. Les fois à venir sont calculées par
 * le serveur à partir des programmations ; rien ne s'écrit ici, sauf « Sauter cette fois ». Le mois est dessiné par
 * FullCalendar ; la semaine, le jour et la fiche d'une fois sont les nôtres.
 */
@Component({
  selector: 'kiwibi-schedule-calendar',
  imports: [BsDatepickerDirective, FormsModule, FullCalendarModule, MoreMenu, NgTemplateOutlet, RouterLink, TranslatePipe],
  templateUrl: './schedule-calendar.html',
  host: { '(document:click)': 'outside($event)', '(document:keydown.escape)': 'close()' },
})
export class ScheduleCalendarView {
  readonly devices = input.required<ScenarioDevice[]>();
  /** Le filtre de départ : un lien « Voir dans le calendrier » depuis la page d'un appareil. */
  readonly start = input<string>('');

  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly toasts = inject(Toasts);
  private readonly catalog = inject(Catalog);
  protected readonly park = inject(Park);
  private readonly rooms = inject(Rooms);
  private readonly scenes = inject(Scenes);
  protected readonly session = inject(Session);

  protected readonly views: { code: CalendarView; name: string }[] = [
    { code: 'day', name: mark('Jour') }, { code: 'week', name: mark('Semaine') }, { code: 'month', name: mark('Mois') },
  ];
  /** Sur téléphone : le mois ne montre que les icônes, la semaine devient une liste. */
  protected readonly small = narrow();
  protected readonly view = signal<CalendarView>(this.small ? 'day' : 'week');
  protected readonly anchor = signal(startOfDay(new Date()));
  protected readonly place = signal('');
  protected readonly device = linkedSignal(() => this.start());
  protected readonly mine = signal(false);
  protected readonly endings = signal(false);
  protected readonly busy = signal(false);
  /** Une autre période, un autre filtre : la fiche ouverte n'a plus sa place. */
  protected readonly chosenKey = linkedSignal<unknown, string | null>({
    source: () => [this.view(), this.anchor(), this.place(), this.device(), this.mine(), this.endings()], computation: () => null,
  });
  protected readonly spot = signal({ top: 0, left: 0 });
  private opener: HTMLElement | null = null;
  private readonly body = viewChild<ElementRef<HTMLElement>>('body');
  private readonly sheet = viewChild<ElementRef<HTMLElement>>('sheet');
  private readonly injector = inject(Injector);
  private readonly clock = inject(Clock);
  /** À la minute : le reste du calendrier n'a pas à suivre l'horloge toutes les cinq secondes. */
  private readonly now = computed(() => Math.floor(this.clock.now() / 60_000) * 60_000);

  protected readonly calendarStyle = calendar;
  protected readonly filters = computed(() => [this.place(), this.device(), this.mine(), this.endings()].filter(Boolean).length);
  /** Ouverts d'office si l'on arrive déjà filtré : on voit pourquoi il manque des fois. */
  protected readonly filtering = linkedSignal(() => !!this.start());

  private readonly period = computed(() => periodOf(this.view(), this.anchor()));
  protected readonly resource = httpResource<ScheduleCalendar>(() => ({
    url: '/api/schedules/calendar',
    params: { from: this.period().from.toISOString(), to: this.period().to.toISOString() },
  }));
  protected readonly data = latest(this.resource);
  private readonly reload = reloader(this.resource);

  private readonly known = computed(() => new Map(this.devices().map((d) => [d.id, d])));
  private readonly names: Names = { words: (id) => this.catalog.of(id), device: (id) => this.known().get(id), room: (target) => this.rooms.nameOf(target), scene: this.scenes.nameOf };
  protected readonly placeDevices = computed(() => this.devices().filter((d) => !this.place() || d.placeId === this.place()));

  private readonly titleDay = dateFormat({ weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' });
  private readonly titleMonth = dateFormat({ month: 'long', year: 'numeric' });
  private readonly shortDay = dateFormat({ day: 'numeric', month: 'short' });
  private readonly phoneDay = dateFormat({ weekday: 'short', day: 'numeric', month: 'long' });
  /** « 6:30 AM » : le zéro de « 06:30 AM » ne tient pas dans une case. */
  private readonly shortHour = dateFormat({ hour: 'numeric', minute: '2-digit' });
  private readonly weekday = dateFormat({ weekday: 'short' });
  private readonly headDay = dateFormat({ weekday: 'long', day: 'numeric', month: 'long' });

  /** Toutes les fois de la période, filtrées, dans l'ordre. */
  protected readonly shown = computed<Shown[]>(() => {
    const found = this.data();
    if (!found) return [];
    const schedules = new Map(found.schedules.map((s) => [s.id, s]));
    const me = this.session.profile()?.id;
    // Pendant qu'une autre période se lit, la précédente est encore là : on n'en montre rien de trop.
    const [from, to] = [this.period().from.getTime(), this.period().to.getTime()];
    const nameOf = (id: string) => {
      const s = schedules.get(id);
      return !s ? '' : s.room || s.scene ? stepText(s, this.names) ?? '' : `${targetText(s, this.names) ?? ''}, ${this.whatOf(s)}`;
    };
    return [...found.times].sort((a, b) => a.at.localeCompare(b.at)).flatMap((time) => {
      const schedule = schedules.get(time.scheduleId);
      if (!schedule) return [];
      const device = this.known().get(schedule.deviceId ?? '');
      const scene = this.scenes.find(schedule.scene);
      const placeId = (schedule.room ?? scene ?? device)?.placeId;
      const at = new Date(time.at);
      if (at.getTime() < from || at.getTime() >= to) return [];
      const tone = stateTone(time.state);
      // Une ampoule derrière une passerelle : c'est elle que l'on commande.
      // Le chauffage est en orange ici : à côté des autres, le bleu des mesures le ferait passer pour du froid.
      const kind = schedule.type === sceneOrder ? { icon: scene ? lookOf(scene.icon).icon : sceneIcon, color: 'switch' }
        : schedule.room || schedule.data['element'] ? { icon: 'bi-lightbulb', color: 'switch' }
        : device?.kind.category === 'climate' ? { icon: 'bi-thermometer-half', color: 'heat' } : device?.kind;
      if (schedule.undoes && !this.endings()) return [];
      if (this.mine() && schedule.author?.id !== me) return [];
      if (this.device() && schedule.deviceId !== this.device()) return [];
      if (this.place() && placeId !== this.place()) return [];
      return [{
        key: `${time.scheduleId}|${time.at}`, time, schedule, device, placeId,
        at, hour: (language() === 'en' ? this.shortHour : sunHour)().format(at), color: kind?.color ?? 'other', past: at.getTime() < this.now() && time.state !== 'waiting',
        icon: kind?.icon ?? orderIcon(this.names.words(schedule.deviceId ?? '').order(schedule.type)),
        name: targetText(schedule, this.names) ?? (schedule.type === sceneOrder ? t('Ambiance supprimée') : ''), what: this.whatOf(schedule), state: stateText(time), tone,
        mark: marks[tone] ?? (tone === 'plain' && schedule.sun ? (schedule.sun === 'rise' ? 'bi-sunrise' : 'bi-sunset') : ''),
        conflict: time.conflictWith ? nameOf(time.conflictWith) : null,
      }];
    });
  });

  protected readonly chosen = computed(() => this.shown().find((s) => s.key === this.chosenKey()) ?? null);

  /** Les sept jours de la semaine montrée, avec leurs fois. */
  protected readonly week = computed(() => {
    const today = dayKey(new Date(this.now()));
    const chosen = dayKey(this.anchor());
    return Array.from({ length: 7 }, (_, i) => addDays(startOfWeek(this.anchor()), i)).map((date) => {
      const key = dayKey(date);
      return {
        key, date, number: date.getDate(), short: this.weekday().format(date), name: this.headDay().format(date), today: key === today, on: key === chosen,
        times: this.shown().filter((s) => dayKey(s.at) === key),
      };
    });
  });
  /** Les bandes de la semaine : une bande sans rien ne prend pas de place. */
  protected readonly parts = computed(() => dayParts
    .map((part) => ({ part, ...partNames[part], days: this.week().map((day) => ({ ...day, times: day.times.filter((s) => partOf(s.at) === part) })) }))
    .filter((row) => row.days.some((day) => day.times.length)));

  /** Le soleil de la journée, si toutes ses fois sont dans un même lieu et que l'on connaît sa position. Le serveur le donne à partir d'aujourd'hui. */
  private readonly sunOf = computed(() => {
    if (this.view() !== 'day') return null;
    const places = new Set(this.shown().map((s) => s.placeId));
    const place = this.place() || (places.size === 1 ? [...places][0] : null);
    const ahead = Math.round((this.anchor().getTime() - startOfDay(new Date(this.now())).getTime()) / 86_400_000);
    if (!place || ahead < 0 || ahead > 27 || !this.park.places()?.find((p) => p.id === place)?.position) return null;
    return `${place}|${ahead + 1}`;
  });
  private readonly sun = httpResource<SunDay[]>(() => {
    const [place, days] = this.sunOf()?.split('|') ?? [];
    return place ? { url: `/api/places/${place}/sun`, params: { zone: localZone(), days } } : undefined;
  });
  /** Le fil de la journée : ses fois, le soleil, et maintenant. */
  protected readonly lines = computed(() => {
    const day = dayKey(this.anchor());
    const sun = this.sun.hasValue() ? this.sun.value()?.find((d) => d.day === day) : null;
    const sign = (at: string | number | null | undefined, name: string, icon: string, now = false) =>
      at ? [{ at: new Date(at), hour: sunHour().format(new Date(at)), name, icon, now, one: null }] : [];
    const signs = [
      ...sign(sun?.rise, t('Lever du soleil'), 'bi-sunrise'), ...sign(sun?.set, t('Coucher du soleil'), 'bi-sunset'),
      ...sign(day === dayKey(new Date(this.now())) ? this.now() : null, t('Maintenant'), '', true),
    ];
    return [...signs, ...this.shown().map((one) => ({ at: one.at, hour: one.hour, name: '', icon: '', now: false, one }))]
      .sort((a, b) => a.at.getTime() - b.at.getTime());
  });

  private readonly calendar = viewChild<FullCalendarComponent>('calendar');

  /** Les fois du mois, pour FullCalendar : la teinte de l'appareil et son icône (styles/_calendar.scss). */
  private readonly events = computed<EventInput[]>(() => this.shown().map((s) => ({
    id: s.key, title: `${s.name}, ${s.what}`, start: s.time.at,
    className: `kb-fc-event kb-kind-${s.color} tone-${s.tone}${s.past ? ' past' : ''}${s.key === this.chosenKey() ? ' chosen' : ''}`,
    extendedProps: { icon: s.icon, conflict: s.conflict, mark: s.mark },
  })));

  protected readonly options = computed<CalendarOptions>(() => ({
    // Le thème donne au calendrier ses classes ; ses couleurs sont les nôtres (styles/_calendar.scss).
    plugins: [classicTheme, dayGridPlugin],
    locales: [french],
    locale: language(),
    // Les heures du serveur sont des instants : on les montre à l'heure du navigateur, comme le reste de Kiwibi.
    timeZone: 'local',
    // Notre barre, nos boutons : la date vient de nos signaux (effet ci-dessous).
    headerToolbar: false,
    initialView: 'dayGridMonth',
    initialDate: untracked(() => this.anchor()),
    firstDay: 1,
    fixedWeekCount: true,
    height: 'auto',
    eventDisplay: 'block',
    eventTimeFormat: { hour: '2-digit', minute: '2-digit' },
    dayMaxEvents: this.small ? 2 : 3,
    navLinks: true,
    navLinkDayClick: (date: Date) => this.openDay(date),
    events: this.events(),
    eventClick: (info: EventClickInfo) => {
      info.jsEvent.preventDefault();
      this.choose(this.shown().find((s) => s.key === info.event.id) ?? null, info.el);
    },
    // Au clavier et pour les lecteurs d'écran : chaque fois est un bouton qui dit tout.
    eventDidMount: (info) => {
      const s = this.shown().find((x) => x.key === info.event.id);
      if (!s) return;
      info.el.setAttribute('role', 'button');
      info.el.setAttribute('tabindex', '0');
      info.el.setAttribute('aria-label', this.label(s));
      info.el.addEventListener('keydown', (event) => {
        if (event.key !== 'Enter' && event.key !== ' ') return;
        event.preventDefault();
        this.choose(s, info.el);
      });
    },
  }));

  protected readonly title = computed(() => {
    const { days } = this.period();
    if (this.view() === 'day') return (this.small ? this.phoneDay() : this.titleDay()).format(days[0]);
    if (this.view() === 'month') return this.titleMonth().format(this.anchor());
    return `${this.shortDay().format(days[0])} – ${this.shortDay().format(days[6])}`;
  });

  constructor() {
    refreshOnChange(this.reload, 1000);
    calendarLanguage();
    // FullCalendar suit le mois choisi dans notre barre.
    effect(() => {
      const anchor = this.anchor();
      const api = this.calendar()?.getApi();
      if (api) untracked(() => api.gotoDate(anchor));
    });
  }

  private whatOf(schedule: Schedule): string {
    if (schedule.type === sceneOrder) return t('Lancer une ambiance');
    if (schedule.room) return schedule.data[lightsOrder] === 'on' ? t('Allumer les lumières') : t('Éteindre les lumières');
    // « Allumer » suffit : « Marche ou arrêt » prendrait la moitié d'une case.
    const order = this.names.words(schedule.deviceId ?? '').order(schedule.type);
    if (schedule.type === 'switch' && order) return summary(order, schedule.data);
    return stepText(schedule, this.names) ?? order?.name ?? schedule.type;
  }

  protected label(s: Shown): string {
    return t('{{time}}, {{name}}, {{what}} : {{state}}', { time: this.when(s), name: s.name, what: s.what, state: s.state })
      + (s.conflict ? ` · ${t('En même temps que {{other}}', { other: s.conflict })}` : '');
  }

  protected when(s: Shown): string {
    return dateTime(s.time.at);
  }

  protected repeat(schedule: Schedule): string {
    return timetableText(schedule);
  }

  /** L'heure de son fuseau, si ce n'est pas celui du navigateur. */
  protected origin(s: Shown): string | null {
    const here = Intl.DateTimeFormat().resolvedOptions().timeZone;
    if (s.schedule.timeZone === here) return null;
    return new Intl.DateTimeFormat(undefined, { hour: '2-digit', minute: '2-digit', timeZone: s.schedule.timeZone }).format(new Date(s.time.at))
      + ` (${s.schedule.timeZone})`;
  }

  /** Ouvre la fiche juste sous la fois touchée ; sur téléphone, la feuille de styles la met en bas de l'écran. */
  protected choose(s: Shown | null, from: HTMLElement): void {
    if (!s || this.chosenKey() === s.key) return this.close();
    const [host, one] = [this.body()!.nativeElement, from.getBoundingClientRect()];
    const box = host.getBoundingClientRect();
    this.opener = from;
    this.chosenKey.set(s.key);
    afterNextRender(() => {
      const sheet = this.sheet()?.nativeElement;
      if (!sheet) return;
      this.spot.set({ top: one.bottom - box.top + 6, left: Math.max(0, Math.min(one.left - box.left, host.clientWidth - sheet.offsetWidth)) });
      sheet.focus({ preventScroll: true });
      setTimeout(() => sheet.scrollIntoView({ block: 'nearest' }));
    }, { injector: this.injector });
  }

  protected close(): void {
    const key = this.chosenKey();
    if (!key) return;
    this.chosenKey.set(null);
    // Le calendrier relu entre-temps a pu redessiner la fois touchée : c'est alors la nouvelle qui reprend la main.
    const opener = this.opener?.isConnected ? this.opener
      : [...this.body()!.nativeElement.querySelectorAll<HTMLElement>('[data-key]')].find((one) => one.dataset['key'] === key);
    opener?.focus({ preventScroll: true });
  }

  /** Toucher ailleurs ferme la fiche, sauf dans ce qu'elle a elle-même ouvert. */
  protected outside(event: Event): void {
    if (this.chosenKey() && !(event.target as Element).closest?.('.kb-cal-sheet, .kb-cal-time, .kb-fc-event, .dropdown-menu, .modal, kiwibi-toasts')) this.chosenKey.set(null);
  }

  protected actions(s: Shown): MenuAction[] {
    return [
      s.schedule.enabled
        ? { icon: 'bi-pause-circle', name: t('Suspendre'), disabled: this.busy(), run: () => this.toggle(s) }
        : { icon: 'bi-play-circle', name: t('Reprendre'), disabled: this.busy(), run: () => this.toggle(s) },
      s.schedule.deviceId
        ? { icon: 'bi-cpu', name: t("Voir l'appareil"), link: `/devices/${s.schedule.deviceId}`, params: { tab: 'orders' } }
        : { icon: 'bi-clock', name: t('Voir les commandes programmées'), link: '/automations', params: { tab: 'schedules' } },
    ];
  }

  protected clear(): void {
    this.place.set('');
    this.device.set('');
    this.mine.set(false);
    this.endings.set(false);
  }

  protected step(direction: 1 | -1): void {
    this.anchor.set(move(this.view(), this.anchor(), direction));
  }

  protected today(): void {
    this.anchor.set(startOfDay(new Date()));
  }

  protected go(date: Date | null | undefined): void {
    if (date && dayOf(date) !== dayOf(this.anchor())) this.anchor.set(startOfDay(date));
  }

  protected openDay(date: Date): void {
    this.anchor.set(startOfDay(date));
    this.view.set('day');
  }

  protected async skip(s: Shown, skipping: boolean): Promise<void> {
    await this.send(() => this.http.post(`/api/schedules/${s.schedule.id}/skip`, { at: skipping ? s.time.at : null }),
      skipping ? t('Cette fois sera sautée.') : t('Cette fois partira.'));
  }

  protected async toggle(s: Shown): Promise<void> {
    await this.send(() => this.http.put(`/api/schedules/${s.schedule.id}/enabled`, { enabled: !s.schedule.enabled }), null);
  }

  protected async edit(s: Shown): Promise<void> {
    const device = s.device;
    const { done } = await this.dialogs.open(ScheduleDialog, {
      ...(device && { device, targets: targetsOf(device, this.catalog.of(device.id)) }), schedule: s.schedule,
    });
    if (done) this.reload();
  }

  private async send(request: () => ReturnType<HttpClient['post']>, done: string | null): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    try {
      await firstValueFrom(request());
      if (done) this.toasts.success(done);
    } catch (error) {
      this.toasts.failure(errorMessage(error));
    } finally {
      this.busy.set(false);
      this.reload();
    }
  }
}
