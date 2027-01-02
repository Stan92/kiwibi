import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { fetchFile } from '../../core/download';
import { PageError } from '../../core/errors';
import { day } from '../../core/format';
import { mark, t } from '../../core/translation';
import { dayOf, DateField } from '../../shared/date-field';
import { DeviceAdd } from '../../shared/device-add';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';
import { Pick } from '../../shared/pick';

const maxDevices = 10;

/** Les deux jours d'une période toute prête, à l'heure de ce navigateur. */
export function exportDays(period: 'week' | 'month', now: Date): { from: string; to: string } {
  const [year, month, date] = [now.getFullYear(), now.getMonth(), now.getDate()];
  return period === 'week'
    ? { from: dayOf(new Date(year, month, date - 6)), to: dayOf(now) }
    : { from: dayOf(new Date(year, month - 1, 1)), to: dayOf(new Date(year, month, 0)) };
}

/** Exporter des mesures : lesquelles, quelle période, quel détail. Le fichier dit aussi ce qui manque. */
@Component({
  imports: [DeviceAdd, DialogFrame, TranslatePipe, Pick, DateField],
  template: `
    <kiwibi-dialog
      [heading]="'Exporter des mesures' | translate" [label]="(busy() ? text.busy : text.go) | translate" [busy]="busy()" [error]="error()"
      (save)="save()" (cancel)="close()"
    >
      <div class="d-grid gap-3">
        <div role="group" aria-labelledby="export-what">
          <div class="form-label" id="export-what">{{ 'Les mesures' | translate }}</div>
          <ul class="kb-export-list">
            @for (measure of measures; track measure.code) {
              <li><label>
                <span><strong>{{ measure.name }}</strong><span class="small text-secondary">{{ device.name }}</span></span>
                <input type="checkbox" class="form-check-input" [checked]="!left().has(measure.code)" (change)="toggle(measure.code)" />
              </label></li>
            }
            @for (other of others(); track other.id) {
              <li><div>
                <span><strong>{{ other.name }}</strong><span class="small text-secondary">{{ 'Toutes ses mesures' | translate }}</span></span>
                <button type="button" class="btn-close" [attr.aria-label]="'Retirer {{name}}' | translate: { name: other.name }" (click)="remove(other.id)"></button>
              </div></li>
            }
          </ul>
          @if (others().length < most) { <kiwibi-device-add [taken]="taken()" [label]="'Ajouter un autre appareil' | translate" (add)="add($event)" /> }
        </div>
        <div>
          <kiwibi-pick [label]="'La période' | translate" [choices]="periods()" [(value)]="period" />
          @if (period() === 'dates') {
            <div class="row g-2 mt-1">
              <div class="col-6"><label class="form-label" for="export-from">{{ 'Du' | translate }}</label><kiwibi-date fieldId="export-from" [(value)]="from" /></div>
              <div class="col-6"><label class="form-label" for="export-to">{{ 'Au' | translate }}</label><kiwibi-date fieldId="export-to" [(value)]="to" /></div>
            </div>
          } @else {
            <p class="form-text mb-0">{{ 'Du {{from}} au {{to}}' | translate: shown() }}</p>
          }
        </div>
        <kiwibi-pick [label]="'Le détail' | translate" [choices]="details()" [(value)]="detail" />
        <div>
          <kiwibi-pick [label]="'Le fichier' | translate" [choices]="formats()" [(value)]="format" />
          @if (format() === 'csv') { <p class="form-text mb-0">{{ 'Pour un autre logiciel : une archive ZIP de deux fichiers.' | translate }}</p> }
        </div>
        <p class="kb-well d-flex gap-2 mb-0"><i class="bi bi-info-circle" aria-hidden="true"></i><span>{{ "S'il manque des mesures sur cette période, le fichier le dira, avec les heures." | translate }}</span></p>
      </div>
    </kiwibi-dialog>
  `,
})
export class ExportDialog extends DialogBase {
  /** L'appareil d'où l'on vient, et ce qu'il mesure. */
  device!: { id: string; name: string };
  measures: { code: string; name: string }[] = [];
  /** Le fichier a été fait en CSV : trop de lignes pour Excel. */
  tooBig = false;

  private readonly http = inject(HttpClient);
  protected readonly most = maxDevices - 1;
  protected readonly text = { go: mark('Télécharger'), busy: mark('Préparation…') };
  protected readonly left = signal<ReadonlySet<string>>(new Set());
  protected readonly others = signal<{ id: string; name: string }[]>([]);
  protected readonly taken = computed(() => [this.device.id, ...this.others().map((o) => o.id)]);
  protected readonly period = signal<'week' | 'month' | 'dates' | null>('week');
  protected readonly detail = signal<'all' | 'hourly' | null>('all');
  protected readonly format = signal<'excel' | 'csv' | null>('excel');
  protected readonly from = signal('');
  protected readonly to = signal('');

  protected readonly periods = computed(() => [{ key: 'week' as const, name: t('7 jours') }, { key: 'month' as const, name: t('Mois dernier') }, { key: 'dates' as const, name: t('Deux dates') }]);
  protected readonly details = computed(() => [{ key: 'all' as const, name: t('Toutes les mesures') }, { key: 'hourly' as const, name: t('Une ligne par heure') }]);
  protected readonly formats = computed(() => [{ key: 'excel' as const, name: 'Excel' }, { key: 'csv' as const, name: 'CSV' }]);
  private readonly days = computed(() => {
    const period = this.period();
    return period === 'week' || period === 'month' ? exportDays(period, new Date()) : { from: this.from(), to: this.to() };
  });
  protected readonly shown = computed(() => ({ from: day(this.days().from), to: day(this.days().to) }));

  protected toggle(code: string): void {
    this.left.update((left) => {
      const next = new Set(left);
      if (!next.delete(code)) next.add(code);
      return next;
    });
  }

  protected add(device: { id: string; name: string }): void {
    this.others.update((all) => [...all, { id: device.id, name: device.name }]);
  }

  protected remove(id: string): void {
    this.others.update((all) => all.filter((o) => o.id !== id));
  }

  protected save(): Promise<void> {
    return this.run(async () => {
      const metrics = this.measures.map((m) => m.code).filter((code) => !this.left().has(code));
      if (!metrics.length && !this.others().length) throw new PageError(t('Choisissez au moins une mesure.'));
      const { from, to } = this.days();
      if (!from || !to) throw new PageError(t('Choisissez les deux dates.'));
      const body = {
        devices: [...(metrics.length ? [{ id: this.device.id, metrics }] : []), ...this.others().map((o) => ({ id: o.id }))],
        from, to, timeZone: Intl.DateTimeFormat().resolvedOptions().timeZone, detail: this.detail(), format: this.format(),
      };
      const name = await fetchFile(this.http, '/api/measurements/export', body);
      this.tooBig = this.format() === 'excel' && !name.endsWith('.xlsx');
    });
  }
}
