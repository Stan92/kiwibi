import { httpResource } from '@angular/common/http';
import { Component, computed, input } from '@angular/core';
import { Vocabulary } from '../../core/catalog';
import { Point } from '../../core/chart';
import { latest } from '../../core/latest';
import { MeasureChart } from '../../shared/measure-chart';

const DAY = 24 * 3600_000;

/** La courbe d'un widget sur 24 heures. Relue seulement quand une nouvelle mesure arrive (« version »). */
@Component({
  selector: 'kiwibi-wall-chart',
  imports: [MeasureChart],
  template: `
    <kiwibi-chart
      [metric]="metric()" [name]="name()" [points]="points()" [from]="span().from" [to]="span().to"
      [loading]="!read()" [words]="words()" [bare]="true"
    />
  `,
})
export class WallChart {
  readonly index = input.required<number>();
  readonly metric = input.required<string>();
  readonly name = input.required<string>();
  readonly words = input.required<Vocabulary>();
  /** L'heure de la dernière mesure : quand elle change, la courbe est relue. */
  readonly version = input<string | null>(null);

  private readonly resource = httpResource<Point[]>(() => ({ url: `/api/wall/widgets/${this.index()}/chart`, params: { v: this.version() ?? '' } }));
  protected readonly read = latest(this.resource);
  protected readonly points = computed(() => this.read() ?? []);
  /** Jusqu'à maintenant, au moment de la lecture. */
  protected readonly span = computed(() => {
    this.read();
    const to = Date.now();
    return { from: to - DAY, to };
  });
}
