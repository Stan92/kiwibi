import { Location } from '@angular/common';
import { httpResource } from '@angular/common/http';
import { Component, computed, effect, inject, input, linkedSignal, signal, untracked } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { Catalog } from '../../core/catalog';
import { Clock } from '../../core/clock';
import { errorMessage } from '../../core/errors';
import { time } from '../../core/format';
import { latest } from '../../core/latest';
import { dateFormat } from '../../core/locale';
import { modeName } from '../../core/modes';
import {
  MomentLine, MomentsDay, aroundMs, dayAround, linesOf, minuteMs, modeAt, nextLine, otherDay, stateAt, stateValue, valueAt,
} from '../../core/moments';
import { Park } from '../../core/park';
import { refreshOnChange, reloader } from '../../core/refresh';
import { Rooms } from '../../core/rooms';
import { t } from '../../core/translation';
import { Band } from '../../shared/band';
import { DateField, dayOf } from '../../shared/date-field';
import { MeasureChart } from '../../shared/measure-chart';
import { Pick } from '../../shared/pick';
import { Swatch } from '../../shared/swatch';
import { PhotoImage } from '../devices/photo-image';

const longDay = dateFormat({ weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' });

/** Une journée d'un lieu, à l'heure que l'on choisit : ce qu'il y faisait, et ce qui s'y est passé. */
@Component({
  imports: [Band, DateField, MeasureChart, PhotoImage, Pick, RouterLink, Swatch, TranslatePipe],
  templateUrl: './moments.html',
})
export class MomentsPage {
  /** D'où l'on vient : un lieu, ou un appareil de ce lieu ; et l'instant à montrer. */
  readonly place = input<string>();
  readonly device = input<string>();
  readonly room = input<string>();
  readonly at = input<string>();

  private readonly catalog = inject(Catalog);
  private readonly clock = inject(Clock);
  private readonly location = inject(Location);
  private readonly router = inject(Router);
  protected readonly park = inject(Park);
  protected readonly rooms = inject(Rooms);

  /** L'instant choisi. */
  protected readonly moment = linkedSignal(() => {
    const asked = Date.parse(this.at() ?? '');
    return Number.isNaN(asked) ? Date.now() : Math.min(asked, Date.now());
  });
  private readonly chosen = linkedSignal(() => this.place() ?? null);
  protected readonly roomId = linkedSignal(() => this.room() ?? '');

  // Deux nombres, et non un objet neuf à chaque minute : la journée n'est relue que si elle change.
  protected readonly from = computed(() => dayAround(this.moment()).from);
  protected readonly to = computed(() => dayAround(this.moment()).to);
  protected readonly day = computed(() => dayOf(new Date(this.from())));
  protected readonly dayName = computed(() => longDay().format(this.from()));
  protected readonly today = computed(() => this.to() > this.clock.now());

  private readonly request = computed(() => {
    const [place, device] = [this.chosen(), this.device()];
    const target: Record<string, string> | null = place ? { place } : device ? { device } : this.park.places()?.length ? { place: this.park.places()![0].id } : null;
    if (!target) return undefined;
    const room = this.roomId();
    return {
      url: '/api/moments',
      params: { ...target, ...(room ? { room } : {}), from: new Date(this.from()).toISOString(), to: new Date(this.to()).toISOString() },
    };
  });
  private readonly resource = httpResource<MomentsDay>(this.request);
  protected readonly data = latest(this.resource, () => JSON.stringify(this.request()?.params));
  protected readonly failure = computed(() => (this.resource.error() ? errorMessage(this.resource.error()) : null));
  protected readonly reload = reloader(this.resource);

  protected readonly placeId = computed(() => this.chosen() ?? this.data()?.placeId ?? (this.device() ? null : this.park.places()?.[0]?.id ?? null));
  protected readonly places = computed(() => (this.park.places() ?? []).map(({ id, name }) => ({ key: id, name })));
  protected readonly roomChoices = computed(() => {
    const own = this.rooms.in(this.placeId());
    return own.length ? [{ key: '', name: t('Tout le lieu') }, ...own.map(({ id, name }) => ({ key: id, name }))] : [];
  });

  /** La minute choisie, depuis minuit ; elle compte jusqu'à sa dernière seconde. */
  protected readonly minute = computed(() => Math.floor((this.moment() - this.from()) / minuteMs));
  protected readonly last = computed(() => Math.round((this.to() - this.from()) / minuteMs) - 1);
  private readonly cursor = computed(() => this.from() + (this.minute() + 1) * minuteMs - 1);
  protected readonly hour = computed(() => time(new Date(this.moment()).toISOString()));

  protected readonly lines = computed(() => {
    const day = this.data();
    return day ? linesOf(day, (device) => this.catalog.of(device), (device) => this.catalog.contractOf(device)?.kinds ?? []) : [];
  });
  /** Un repère par minute où il s'est passé quelque chose. */
  protected readonly marks = computed(() => {
    const found = new Map<number, boolean>();
    for (const line of this.lines()) {
      const minute = Math.floor((line.at - this.from()) / minuteMs);
      found.set(minute, line.alert || (found.get(minute) ?? false));
    }
    return [...found].map(([minute, alert]) => ({ minute, alert, left: (minute / this.last()) * 100 }));
  });
  protected readonly before = computed(() => nextLine(this.lines(), this.cursor(), -1));
  protected readonly after = computed(() => nextLine(this.lines(), this.cursor(), 1));
  protected readonly around = computed(() =>
    this.lines().filter((line) => Math.abs(line.at - this.moment()) <= aroundMs).map((line) => ({ ...line, time: time(new Date(line.at).toISOString()) })));

  private readonly measures = computed(() => {
    const names = new Map(this.data()?.devices.map((d) => [d.id, d.name]));
    return (this.data()?.measures ?? []).map(({ deviceId, metric, points }) => ({
      key: `${deviceId}/${metric}`, deviceId, metric, points, name: this.catalog.of(deviceId).name(metric), device: names.get(deviceId) ?? '',
    }));
  });
  /** Ce que l'on lisait à cet instant, mesure par mesure. */
  protected readonly readings = computed(() =>
    this.measures().map((one) => {
      const value = valueAt(one.points, this.cursor());
      return { ...one, value: value === null ? null : this.catalog.of(one.deviceId).measure({ metric: one.metric, value }) };
    }));
  protected readonly states = computed(() =>
    (this.data()?.states ?? []).map((state) => {
      const value = stateAt(state, this.cursor());
      return {
        key: `${state.deviceId}/${state.element}/${state.signal}`, name: state.name,
        value: value === null ? null : stateValue(state, value, this.catalog.of(state.deviceId)),
      };
    }));
  protected readonly mode = computed(() => {
    const mode = this.data()?.mode;
    const code = mode && modeAt(mode, this.cursor());
    return code ? modeName(code) : null;
  });
  private readonly wanted = signal<string | null>(null);
  protected readonly shown = computed(() => this.measures().find((m) => m.key === this.wanted()) ?? this.measures()[0] ?? null);

  /** Pendant que l'on fait glisser le curseur, aucune photo n'est demandée. */
  private readonly settled = linkedSignal<number, number>({
    source: this.from, computation: () => untracked(this.cursor),
  });
  protected readonly photo = computed(() => {
    const photo = this.data()?.photos.filter((p) => Date.parse(p.at) <= this.settled()).at(-1);
    return photo && { ...photo, time: time(photo.at), device: this.data()!.devices.find((d) => d.id === photo.deviceId)?.name ?? '' };
  });

  constructor() {
    // Une journée finie ne change plus.
    refreshOnChange(() => { if (this.today()) this.reload(); }, 10_000);
    effect(() => {
      const devices = this.data()?.devices;
      if (devices) untracked(() => this.catalog.follow(devices));
    });
  }

  /** Le curseur bouge ; l'avenir n'a rien à montrer. */
  protected slide(slider: HTMLInputElement): void {
    const wanted = this.from() + +slider.value * minuteMs;
    this.moment.set(Math.min(wanted, Date.now()));
    slider.value = `${this.minute()}`;
  }

  protected go(moment: number): void {
    this.moment.set(Math.min(moment, Date.now()));
    this.settle();
  }

  /** Le curseur est posé : la photo suit, et l'adresse de la page redonne ce moment. */
  protected settle(): void {
    this.settled.set(this.cursor());
    const place = this.placeId();
    const queryParams = { ...(place ? { place } : {}), ...(this.roomId() ? { room: this.roomId() } : {}), at: new Date(this.moment()).toISOString() };
    this.location.replaceState(this.router.serializeUrl(this.router.createUrlTree(['/moments'], { queryParams })));
  }

  protected jump(line: MomentLine | undefined): void {
    if (line) this.go(line.at);
  }

  protected shift(days: number): void {
    this.go(otherDay(this.moment(), days));
  }

  protected pickDay(day: string): void {
    if (!day || day === this.day()) return;
    const [year, month, date] = day.split('-').map(Number);
    const moment = new Date(this.moment());
    moment.setFullYear(year, month - 1, date);
    this.go(moment.getTime());
  }

  protected choosePlace(place: string | null): void {
    this.chosen.set(place);
    this.roomId.set('');
    this.settle();
  }

  protected chooseRoom(room: string | null): void {
    this.roomId.set(room ?? '');
    this.settle();
  }

  protected choose(measure: string): void {
    this.wanted.set(measure);
  }
}
