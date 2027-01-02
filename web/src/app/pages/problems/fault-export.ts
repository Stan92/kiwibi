import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { fetchFile } from '../../core/download';
import { mark } from '../../core/translation';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';
import { Pick } from '../../shared/pick';
import { HistoryChoice } from '../devices/history-filter';

/** Le journal des pannes en fichier, tel que les filtres le montrent. */
@Component({
  imports: [DialogFrame, Pick, TranslatePipe],
  template: `
    <kiwibi-dialog
      [heading]="'Exporter le journal des pannes' | translate" [label]="(busy() ? text.busy : text.go) | translate" [busy]="busy()" [error]="error()"
      (save)="save()" (cancel)="close()"
    >
      <p>{{ (filtered() ? text.filtered : text.all) | translate }}</p>
      <kiwibi-pick [label]="'Le fichier' | translate" [choices]="formats" [(value)]="format" />
      @if (format() === 'csv') { <p class="form-text mb-0">{{ 'Pour un autre logiciel : une archive ZIP.' | translate }}</p> }
      @if (format() === 'json') { <p class="form-text mb-0">{{ 'Pour un programme : une archive ZIP, aux noms de champs en anglais.' | translate }}</p> }
    </kiwibi-dialog>
  `,
})
export class FaultExport extends DialogBase {
  choice!: HistoryChoice;

  private readonly http = inject(HttpClient);
  protected readonly text = {
    go: mark('Télécharger'), busy: mark('Préparation…'),
    filtered: mark('Le fichier contient ce que montrent les filtres choisis.'), all: mark('Le fichier contient toutes les pannes gardées, 12 mois au plus.'),
  };
  protected readonly filtered = computed(() => Object.values(this.choice).some(Boolean));
  protected readonly formats = [{ key: 'excel' as const, name: 'Excel' }, { key: 'csv' as const, name: 'CSV' }, { key: 'json' as const, name: 'JSON' }];
  protected readonly format = signal<'excel' | 'csv' | 'json' | null>('excel');

  protected save(): Promise<void> {
    const { kind, from, to, place, device } = this.choice;
    return this.run(async () => {
      await fetchFile(this.http, '/api/faults/export', {
        kind: kind || null, from: from || null, to: to || null, place: place || null, device: device || null,
        timeZone: Intl.DateTimeFormat().resolvedOptions().timeZone, format: this.format(),
      });
    });
  }
}
