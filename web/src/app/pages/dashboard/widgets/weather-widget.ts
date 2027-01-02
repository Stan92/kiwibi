import { httpResource } from '@angular/common/http';
import { Component, computed, inject, input } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { Clock } from '../../../core/clock';
import { latest } from '../../../core/latest';
import { WallWeather, weatherIcon } from '../../../core/walls';
import { t } from '../../../core/translation';
import { withUnit } from '../../../core/catalog';

/** Le temps d'un lieu, relu deux fois par heure. */
@Component({
  selector: 'kiwibi-weather-widget',
  imports: [TranslatePipe],
  template: `
    <span class="kb-tile-title">{{ place() }}</span>
    @if (view(); as now) {
      <div class="kb-tile-value"><i class="bi" [class]="now.icon" aria-hidden="true"></i> {{ now.temperature }}</div>
      <small>{{ now.next }}</small>
    } @else if (!resource.isLoading()) {
      <small>{{ "La météo n'est pas disponible pour le moment." | translate }}</small>
    }
  `,
})
export class WeatherWidget {
  readonly placeId = input.required<string>();
  readonly place = input.required<string>();

  private readonly clock = inject(Clock);
  private readonly turn = computed(() => Math.floor(this.clock.now() / 1_800_000));
  protected readonly resource = httpResource<WallWeather | null>(() => {
    this.turn();
    return { url: `/api/places/${this.placeId()}/weather` };
  });
  private readonly read = latest(this.resource, this.placeId);
  protected readonly view = computed(() => {
    const now = this.read()?.now;
    if (!now || now.temperature === null) return null;
    const [, tomorrow] = this.read()!.days;
    return {
      icon: weatherIcon(now.code), temperature: degrees(now.temperature),
      next: tomorrow && tomorrow.min !== null && tomorrow.max !== null ? t('Demain : de {{min}} à {{max}}', { min: Math.round(tomorrow.min), max: degrees(tomorrow.max) }) : '',
    };
  });
}

const degrees = (value: number) => withUnit(String(Math.round(value)), '°C');
