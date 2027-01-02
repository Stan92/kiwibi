import { Component, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { Catalog } from '../../../core/catalog';
import { Clock } from '../../../core/clock';
import { ago } from '../../../core/format';
import { HomeDevice } from '../../../core/home';

/** Une mesure, en grand. */
@Component({
  selector: 'kiwibi-value-widget',
  imports: [RouterLink, TranslatePipe],
  template: `
    <a class="kb-tile-title" [routerLink]="['/devices', device().id]" [queryParams]="{ tab: 'measures' }">{{ name() }}</a>
    @if (reading(); as now) {
      <div class="kb-tile-value">{{ now.text }}</div>
      <small>{{ now.age }}@if (!device().online) {&nbsp;· {{ 'Hors ligne' | translate }}}</small>
    } @else {
      <small>{{ 'Aucune mesure pour le moment.' | translate }}</small>
    }
  `,
})
export class ValueWidget {
  readonly device = input.required<HomeDevice>();
  readonly metric = input.required<string>();
  readonly name = input.required<string>();

  private readonly catalog = inject(Catalog);
  private readonly clock = inject(Clock);
  protected readonly reading = computed(() => {
    const now = this.device().latest.find((l) => l.metric === this.metric());
    return now ? { text: this.catalog.of(this.device().id).measure(now), age: ago(now.at, this.clock.now()) } : null;
  });
}
