import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, inject, linkedSignal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { latest } from '../../core/latest';
import { SensorValues } from '../../core/sensors';
import { durationText } from '../../core/timed';
import { t } from '../../core/translation';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';

/** En minutes. Le serveur accepte d'un quart d'heure à une semaine. */
const choices = [15, 30, 60, 180, 360, 720, 1440, 2880, 10_080];

/** « 2 jours », « 1 h 30 ». */
const spoken = (minutes: number): string => {
  const days = minutes / 1440;
  return !Number.isInteger(days) ? durationText(minutes) : days === 1 ? t('1 jour') : t('{{count}} jours', { count: days });
};

/** Après combien de temps sans message un capteur du commerce est dit silencieux. */
@Component({
  imports: [DialogFrame, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="heading()" [busy]="busy()" [error]="error()" (save)="save()" (cancel)="close()">
      <p>{{ "Ce capteur n'annonce pas son départ : Kiwibi le dit silencieux quand il n'envoie plus rien. Une alerte « hors ligne » part alors, si vous en avez une." | translate }}</p>
      <label class="form-label" for="silence">{{ 'Silencieux après' | translate }}</label>
      <select id="silence" class="form-select" (change)="minutes.set(+$any($event.target).value || null)">
        <option value="0" [selected]="minutes() === null">{{ usual() }}</option>
        @for (one of options(); track one.minutes) { <option [value]="one.minutes" [selected]="minutes() === one.minutes">{{ one.name }}</option> }
      </select>
    </kiwibi-dialog>
  `,
})
export class SilenceDialog extends DialogBase {
  sensor = { id: '', name: '' };

  private readonly http = inject(HttpClient);
  private readonly resource = httpResource<SensorValues>(() => `/api/sensors/${this.sensor.id}/values`);
  private readonly values = latest(this.resource);
  protected readonly minutes = linkedSignal(() => this.values()?.silent ?? null);
  protected readonly heading = computed(() => t('Silence de {{name}}', { name: this.sensor.name }));
  protected readonly usual = computed(() => {
    const usual = this.values()?.usual;
    return usual ? t("D'après son rythme ({{duration}})", { duration: spoken(usual) }) : t("D'après son rythme");
  });
  protected readonly options = computed(() => choices.map((minutes) => ({ minutes, name: spoken(minutes) })));

  protected save(): Promise<void> {
    return this.run(() => firstValueFrom(this.http.put(`/api/sensors/${this.sensor.id}/silence`, { minutes: this.minutes() })));
  }
}
