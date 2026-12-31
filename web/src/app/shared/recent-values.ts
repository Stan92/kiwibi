import { httpResource } from '@angular/common/http';
import { Component, computed, inject, input } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { Catalog } from '../core/catalog';
import { Point } from '../core/chart';
import { latest } from '../core/latest';
import { Device } from '../core/models';

/** Ce qu'une mesure vaut en ce moment, et entre quoi elle a varié ces 7 derniers jours : de quoi choisir un seuil sans deviner. */
@Component({
  selector: 'kiwibi-recent-values',
  imports: [TranslatePipe],
  template: `
    @if (range(); as text) {
      <div class="kb-sun mb-3" role="status">
        <i class="bi bi-info-circle" aria-hidden="true"></i>
        <span>
          @if (now(); as value) {
            <span class="d-block">{{ 'Dernière valeur : {{value}}.' | translate: { value: value } }}</span>
          }
          {{ 'Ces 7 derniers jours : {{range}}.' | translate: { range: text } }}
        </span>
      </div>
    }
  `,
})
export class RecentValues {
  readonly device = input.required<string>();
  readonly metric = input.required<string>();

  private readonly catalog = inject(Catalog);
  private readonly url = computed(() => `/api/devices/${encodeURIComponent(this.device())}`);
  private readonly about = computed(() => `${this.device()} ${this.metric()}`);
  private readonly points = latest(httpResource<Point[]>(() =>
    this.metric() ? { url: `${this.url()}/measurements`, params: { metric: this.metric(), hours: 168 } } : undefined), this.about);
  private readonly card = latest(httpResource<Device>(() => this.url()), this.device);

  protected readonly now = computed(() => {
    const last = this.card()?.latest.find((one) => one.metric === this.metric());
    return last && this.catalog.of(this.device()).measure(last);
  });
  protected readonly range = computed(() => {
    const points = this.points();
    return points?.length
      ? this.catalog.of(this.device()).range(this.metric(), Math.min(...points.map((p) => p.min)), Math.max(...points.map((p) => p.max)))
      : null;
  });
}
