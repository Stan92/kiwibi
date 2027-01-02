import { TranslatePipe } from '@ngx-translate/core';
import { Component, DestroyRef, ElementRef, afterNextRender, computed, inject, input, signal, viewChild } from '@angular/core';
import { Point, UsualRange, segments, timeTicks, usualBand, valueTicks } from '../core/chart';
import { Catalog, Vocabulary } from '../core/catalog';
import { dateTime } from '../core/format';
import { Gap, gapCause, gapSpan } from '../core/gaps';
import { Pager } from './pager';
import { locale } from '../core/locale';
import { mark, t } from '../core/translation';

const HEIGHT = 260;
const PAD = { top: 12, right: 12, bottom: 26, left: 46 };
const ROWS = 10;
let drawn = 0;

/** L'historique d'une grandeur : la moyenne en trait, l'écart entre minimum et maximum en fond. */
@Component({
  selector: 'kiwibi-chart',
  imports: [TranslatePipe, Pager],
  template: `
    <div class="kb-well kb-chart" #frame>
      @if (points().length) {
        <svg
          [attr.width]="width()" [attr.height]="height()" role="img" tabindex="0" [attr.aria-label]="summary()"
          (pointermove)="point($event)" (pointerdown)="point($event)" (pointerleave)="leave()"
          (blur)="leave()" (keydown)="move($event)"
        >
          @if (holes().length) {
            <defs>
              <pattern [attr.id]="hatch" width="7" height="7" patternUnits="userSpaceOnUse" patternTransform="rotate(45)"><line class="stripe" x1="0" y1="0" x2="0" y2="7" /></pattern>
            </defs>
          }
          @for (tick of yTicks(); track tick.value) {
            <line class="grid" [attr.x1]="pad.left" [attr.x2]="width() - pad.right" [attr.y1]="tick.y" [attr.y2]="tick.y" />
            <text class="end" [attr.x]="pad.left - 8" [attr.y]="tick.y + 4">{{ tick.text }}</text>
          }
          @for (tick of xTicks(); track tick.time) {
            <text class="middle" [attr.x]="tick.x" [attr.y]="height() - 8">{{ tick.text }}</text>
          }
          @for (hole of holes(); track hole.x) {
            <rect class="hole" [attr.x]="hole.x" [attr.width]="hole.width" [attr.y]="pad.top" [attr.height]="height() - pad.top - pad.bottom" [style.fill]="'url(#' + hatch + ')'" />
          }
          @for (part of band(); track $index) { <path class="usual" [attr.d]="part" /> }
          @for (part of parts(); track $index) {
            <path class="spread" [attr.d]="part.spread" />
            <path class="line" [attr.d]="part.line" />
            @if (part.dot; as dot) {
              <circle class="dot" [attr.cx]="dot.x" [attr.cy]="dot.y" r="3" />
            }
          }
          @if (future(); as path) { <path class="ahead" [attr.d]="path" /> }
          @if (cursor(); as x) { <line class="moment" [attr.x1]="x" [attr.x2]="x" [attr.y1]="pad.top" [attr.y2]="height() - pad.bottom" /> }
          @if (reading(); as r) {
            <line class="cross" [attr.x1]="r.x" [attr.x2]="r.x" [attr.y1]="pad.top" [attr.y2]="height() - pad.bottom" />
            <circle class="dot ring" [attr.cx]="r.x" [attr.cy]="r.y" r="5" />
          }
        </svg>
        @if (missing(); as m) {
          <div class="kb-tip wide" role="status" [style.left.px]="m.tip" [class.before]="m.before">
            <strong>{{ 'Pas de mesure' | translate }}</strong>
            <div>{{ m.span }}</div>
            <div class="text-secondary">{{ m.cause }}</div>
          </div>
        }
        @if (reading(); as r) {
          <div class="kb-tip" role="status" [style.left.px]="r.tip" [class.before]="r.before">
            <strong>{{ r.average }}</strong>
            @if (r.min !== r.max) {
              <div>{{ 'de {{min}} à {{max}}' | translate: { min: r.min, max: r.max } }}</div>
            }
            @if (r.usual) { <div>{{ "D'habitude : {{range}}" | translate: { range: r.usual } }}</div> }
            <div class="text-secondary">{{ r.at }}</div>
          </div>
        }
      } @else {
        <p class="text-secondary mb-0">{{ loading() ? (text.loading | translate) : (text.empty | translate) }}</p>
      }
    </div>
    @if (future()) {
      <ul class="kb-chart-legend">
        <li><span class="line" aria-hidden="true"></span>{{ 'Mesuré' | translate }}</li>
        <li><span class="ahead" aria-hidden="true"></span>{{ 'Prévu' | translate }}</li>
      </ul>
    }
    @if (band().length) {
      <ul class="kb-chart-legend">
        <li><span class="line" aria-hidden="true"></span>{{ 'Mesure' | translate }}</li>
        <li><span class="usual" aria-hidden="true"></span>{{ "D'habitude à cette heure" | translate }}</li>
      </ul>
      <p class="small text-secondary mb-0">{{ "« D'habitude » vient des 4 dernières semaines, à la même heure. Kiwibi compare, il ne sait pas pourquoi." | translate }}</p>
    }
    @if (points().length && !bare()) {
      <button type="button" class="btn btn-link px-0 mt-2" [attr.aria-expanded]="table()" (click)="table.set(!table())">
        <i class="bi me-1" [class]="table() ? 'bi-chevron-up' : 'bi-table'" aria-hidden="true"></i>{{ table() ? (text.hide | translate) : (text.show | translate) }}
      </button>
      @if (table()) {
        <div class="table-responsive">
          <table class="table table-striped kb-table kb-grid">
            <thead><tr><th scope="col">{{ 'Date' | translate }}</th><th scope="col">{{ 'Moyenne' | translate }}</th><th scope="col">{{ 'Minimum' | translate }}</th><th scope="col">{{ 'Maximum' | translate }}</th></tr></thead>
            <tbody>
              @for (row of rows(); track $index) {
                <tr><td>{{ row.at }}</td><td>{{ row.average }}</td><td>{{ row.min }}</td><td>{{ row.max }}</td></tr>
              }
            </tbody>
          </table>
        </div>
        <kiwibi-pager [label]="'valeurs' | translate" [current]="page()" [total]="points().length" [size]="size" (choose)="wanted.set($event)" />
      }
    }
  `,
})
export class MeasureChart {
  private readonly catalog = inject(Catalog);
  readonly metric = input.required<string>();
  /** L'appareil mesuré : sa carte a pu décrire elle-même cette grandeur. */
  readonly device = input<string | null>(null);
  readonly name = input.required<string>();
  readonly points = input.required<Point[]>();
  /** La durée montrée, en millisecondes depuis 1970 : la courbe va jusqu'à maintenant, même sans mesure récente. */
  readonly from = input.required<number>();
  readonly to = input.required<number>();
  readonly loading = input(false);
  /** La zone habituelle de chaque heure du jour ; vide : Kiwibi ne la connaît pas encore. */
  readonly usual = input<UsualRange[]>([]);
  /** Ce qui est prévu après la dernière mesure, en pointillés ; « to » doit aller jusque-là. */
  readonly ahead = input<{ at: string; level: number }[]>([]);
  /** Les mots à employer, si la page n'a pas le catalogue de la session (l'écran mural). */
  readonly words = input<Vocabulary | null>(null);
  /** Vrai : la courbe seule, sans le tableau des valeurs. */
  readonly bare = input(false);
  /** Vrai : elle prend la hauteur que la page lui laisse (un widget de l'accueil). */
  readonly fill = input(false);

  /** Les périodes sans mesure, rayées. */
  readonly gaps = input<Gap[]>([]);
  /** L'appareil peut garder ses mesures pendant une coupure. */
  readonly keeps = input(true);

  /** Un instant à montrer d'un trait : l'heure choisie dans « Revoir un moment ». */
  readonly at = input<number | null>(null);

  protected readonly text = {
    loading: mark('Chargement…'), empty: mark('Aucune mesure sur cette durée.'),
    hide: mark('Masquer le tableau'), show: mark('Voir les valeurs'),
  };
  protected readonly height = signal(HEIGHT);
  protected readonly pad = PAD;
  private readonly frame = viewChild.required<ElementRef<HTMLElement>>('frame');
  protected readonly width = signal(600);

  constructor() {
    const destroyed = inject(DestroyRef);
    // Dessiné à la vraie largeur : le texte garde sa taille sur un téléphone.
    afterNextRender(() => {
      const observer = new ResizeObserver(([entry]) => {
        this.width.set(Math.max(240, Math.floor(entry.contentRect.width)));
        if (this.fill()) this.height.set(Math.max(130, Math.floor(entry.contentRect.height)));
      });
      observer.observe(this.frame().nativeElement);
      destroyed.onDestroy(() => observer.disconnect());
    });
  }

  private readonly zone = computed(() => (this.points().length ? usualBand(this.usual(), this.from(), this.to()) : []));
  private readonly shown = computed(() => (this.points().length ? this.ahead() : []));
  protected readonly future = computed(() => (this.shown().length < 2 ? null
    : `M${this.shown().map((p) => `${this.x()(Date.parse(p.at)).toFixed(1)},${this.y()(p.level).toFixed(1)}`).join('L')}`));
  private readonly values = computed(() => {
    let [min, max] = [Infinity, -Infinity];
    for (const p of this.points()) [min, max] = [Math.min(min, p.min), Math.max(max, p.max)];
    for (const p of this.shown()) [min, max] = [Math.min(min, p.level), Math.max(max, p.level)];
    for (const p of this.zone().flat()) [min, max] = [Math.min(min, p.low), Math.max(max, p.high)];
    return valueTicks(min, max, 4);
  });
  private readonly x = computed(() => {
    const [from, to, inner] = [this.from(), this.to(), this.width() - PAD.left - PAD.right];
    // Le premier point regroupe des mesures commencées un peu avant.
    return (time: number) => PAD.left + Math.max(0, (time - from) / (to - from)) * inner;
  });
  protected readonly cursor = computed(() => (this.at() === null ? null : this.x()(this.at()!)));
  private readonly y = computed(() => {
    const [low, high] = [this.values()[0], this.values().at(-1)!];
    return (value: number) => PAD.top + ((high - value) / (high - low)) * (this.height() - PAD.top - PAD.bottom);
  });

  protected readonly yTicks = computed(() =>
    this.values().map((value) => ({ value, y: this.y()(value), text: value.toLocaleString(locale()) })),
  );
  protected readonly xTicks = computed(() => {
    const days = this.to() - this.from() > 48 * 3_600_000;
    const format = new Intl.DateTimeFormat(locale(), days ? { day: 'numeric', month: 'short' } : { hour: '2-digit', minute: '2-digit' });
    return timeTicks(this.from(), this.to(), Math.max(2, Math.floor(this.width() / 90)))
      .map((time) => ({ time, x: this.x()(time), text: format.format(time) }))
      // Trop près du bord, le texte serait coupé.
      .filter((tick) => tick.x > PAD.left + 12 && tick.x < this.width() - PAD.right - 12);
  });
  private readonly placed = computed(() =>
    this.points().map((p) => ({ p, x: this.x()(Date.parse(p.at)), y: this.y()(p.average) })),
  );
  protected readonly parts = computed(() =>
    segments(this.points()).map((part) => {
      const at = (p: Point, value: number) => `${this.x()(Date.parse(p.at)).toFixed(1)},${this.y()(value).toFixed(1)}`;
      return {
        line: `M${part.map((p) => at(p, p.average)).join('L')}`,
        spread: `M${[...part.map((p) => at(p, p.max)), ...[...part].reverse().map((p) => at(p, p.min))].join('L')}Z`,
        dot: part.length === 1 ? { x: this.x()(Date.parse(part[0].at)), y: this.y()(part[0].average) } : null,
      };
    }),
  );
  protected readonly band = computed(() =>
    this.zone().map((part) => {
      const at = (time: number, value: number) => `${this.x()(time).toFixed(1)},${this.y()(value).toFixed(1)}`;
      return `M${[...part.map((p) => at(p.time, p.high)), ...[...part].reverse().map((p) => at(p.time, p.low))].join('L')}Z`;
    }),
  );
  protected readonly summary = computed(() => {
    const last = this.points().at(-1)!;
    return t('{{name}} du {{from}} au {{to}}. Dernière valeur : {{last}}. Flèches gauche et droite pour lire les valeurs.', { name: this.name(), from: dateTime(this.points()[0].at), to: dateTime(last.at), last: this.show(last.average) });
  });

  protected readonly hatch = `kb-hatch-${++drawn}`;
  protected readonly holes = computed(() => (!this.points().length ? [] : this.gaps().flatMap((gap) => {
    const [since, until] = [Math.max(Date.parse(gap.since), this.from()), Math.min(Date.parse(gap.until), this.to())];
    const [x, end] = [this.x()(since), this.x()(until)];
    // Trop étroit, il ne se verrait pas : la phrase sous la courbe le compte quand même.
    return until > since && end - x >= 2 ? [{ gap, x, width: end - x }] : [];
  })));
  private readonly inHole = signal<string | null>(null);
  protected readonly missing = computed(() => {
    const hole = this.holes().find((h) => h.gap.since === this.inHole());
    if (!hole) return null;
    const middle = hole.x + hole.width / 2;
    const before = middle > this.width() / 2;
    return { before, tip: before ? middle - 10 : middle + 10, span: gapSpan(hole.gap), cause: gapCause(hole.gap, this.keeps()) };
  });

  protected leave(): void {
    this.hovered.set(null);
    this.inHole.set(null);
  }

  /** Le point lu, gardé par sa date : il reste le bon quand la courbe avance. */
  protected readonly hovered = signal<string | null>(null);
  protected readonly reading = computed(() => {
    const found = this.placed().find(({ p }) => p.at === this.hovered());
    if (!found) return null;
    const { p, x, y } = found;
    const before = x > this.width() / 2;
    const range = this.zone().length ? this.usual().find((r) => r.hour === new Date(p.at).getUTCHours()) : null;
    return {
      x, y, before, tip: before ? x - 10 : x + 10,
      average: this.show(p.average), min: this.show(p.min), max: this.show(p.max), at: dateTime(p.at),
      usual: range ? t('de {{min}} à {{max}}', { min: this.show(range.low), max: this.show(range.high) }) : null,
    };
  });

  protected point(event: PointerEvent): void {
    const x = event.clientX - (event.currentTarget as Element).getBoundingClientRect().left;
    const hole = this.holes().find((h) => x > h.x && x < h.x + h.width);
    this.inHole.set(hole?.gap.since ?? null);
    if (hole) return this.hovered.set(null);
    const nearest = this.placed().reduce((a, b) => (Math.abs(b.x - x) < Math.abs(a.x - x) ? b : a));
    this.hovered.set(nearest.p.at);
  }

  protected move(event: KeyboardEvent): void {
    const step = { ArrowLeft: -1, ArrowRight: 1 }[event.key];
    if (!step) return;
    event.preventDefault();
    this.inHole.set(null);
    const points = this.points();
    const index = points.findIndex((p) => p.at === this.hovered());
    const next = index < 0 ? points.length - 1 : Math.min(points.length - 1, Math.max(0, index + step));
    this.hovered.set(points[next].at);
  }

  protected readonly table = signal(false);
  protected readonly size = ROWS;
  protected readonly wanted = signal(1);
  protected readonly page = computed(() => Math.min(this.wanted(), Math.max(1, Math.ceil(this.points().length / ROWS))));
  protected readonly rows = computed(() =>
    [...this.points()].reverse().slice((this.page() - 1) * ROWS, this.page() * ROWS).map((p) => ({
      at: dateTime(p.at), average: this.show(p.average), min: this.show(p.min), max: this.show(p.max),
    })),
  );

  private show(value: number): string {
    return (this.words() ?? this.catalog.of(this.device())).measure({ metric: this.metric(), value });
  }
}
