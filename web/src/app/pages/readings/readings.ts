import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, input } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { fetchFile } from '../../core/download';
import { day } from '../../core/format';
import { localZone } from '../../core/schedules';
import { t } from '../../core/translation';
import { Band } from '../../shared/band';
import { Outcome, Sending } from '../account/sending';

/** Ouverte par l'e-mail des mesures quand son fichier est trop gros pour y être joint. */
@Component({
  imports: [Band, Outcome, TranslatePipe],
  template: `
    <kiwibi-band [heading]="'Votre fichier de mesures' | translate" />
    <div class="card"><div class="card-body">
      @if (rhythm() && from() && to()) {
        <p>{{ 'Du {{from}} au {{to}}' | translate: shown() }}</p>
        <kiwibi-outcome [error]="sending.error()" [done]="sending.done()" />
        <button type="button" class="btn btn-primary" [disabled]="sending.busy()" (click)="download()">
          <i class="bi bi-download me-2" aria-hidden="true"></i>{{ sending.busy() ? ('Préparation…' | translate) : ('Télécharger' | translate) }}
        </button>
      } @else {
        <p class="mb-0">{{ "Ce lien est incomplet. Ouvrez celui de l'e-mail en entier." | translate }}</p>
      }
    </div></div>
  `,
})
export class Readings {
  readonly rhythm = input<string>();
  readonly from = input<string>();
  readonly to = input<string>();
  private readonly http = inject(HttpClient);
  protected readonly sending = new Sending();
  protected readonly shown = computed(() => ({ from: day(this.from()!), to: day(this.to()!) }));

  protected download(): Promise<void> {
    const body = { rhythm: this.rhythm(), from: this.from(), to: this.to(), timeZone: localZone() };
    return this.sending.run(() => fetchFile(this.http, '/api/me/readings/file', body), t('Fichier téléchargé.'));
  }
}
