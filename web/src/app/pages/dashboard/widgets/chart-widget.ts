import { httpResource } from '@angular/common/http';
import { Component, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Catalog } from '../../../core/catalog';
import { Point } from '../../../core/chart';
import { HomeDevice } from '../../../core/home';
import { latest } from '../../../core/latest';
import { MeasureChart } from '../../../shared/measure-chart';

const day = 24 * 3_600_000;

/** Une mesure sur les dernières 24 heures. Relue seulement quand une nouvelle mesure est arrivée. */
@Component({
  selector: 'kiwibi-chart-widget',
  imports: [MeasureChart, RouterLink],
  template: `
    <a class="kb-tile-title" [routerLink]="['/devices', device().id]" [queryParams]="{ tab: 'measures' }">{{ name() }} <b>{{ now() }}</b></a>
    <kiwibi-chart
      [metric]="metric()" [name]="words().name(metric())" [points]="points() ?? []" [from]="span().from" [to]="span().to"
      [loading]="!points()" [words]="words()" [bare]="true" [fill]="true"
    />
  `,
})
export class ChartWidget {
  readonly device = input.required<HomeDevice>();
  readonly metric = input.required<string>();
  readonly name = input.required<string>();

  private readonly catalog = inject(Catalog);
  protected readonly words = computed(() => this.catalog.of(this.device().id));
  private readonly last = computed(() => this.device().latest.find((l) => l.metric === this.metric()));
  protected readonly now = computed(() => (this.last() ? this.words().measure(this.last()!) : ''));
  private readonly id = computed(() => this.device().id);
  /** Une valeur, pas l'objet entier : il change à chaque lecture de l'accueil. */
  private readonly version = computed(() => this.last()?.at ?? '');
  protected readonly points = latest(httpResource<Point[]>(() => {
    this.version();
    return { url: `/api/devices/${encodeURIComponent(this.id())}/measurements`, params: { metric: this.metric(), hours: 24 } };
  }));
  /** Jusqu'à maintenant, au moment de la lecture. */
  protected readonly span = computed(() => {
    this.points();
    const to = Date.now();
    return { from: to - day, to };
  });
}
