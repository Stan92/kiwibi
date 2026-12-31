import { TranslatePipe } from '@ngx-translate/core';
import { Component, computed, inject, input, signal } from '@angular/core';
import { Assistant, Output } from '../core/assistant';
import { errorMessage, fileError } from '../core/errors';
import { locale } from '../core/locale';
import { t } from '../core/translation';

/** Un fichier Excel préparé par Kiwa, ou l'e-mail qu'il a envoyé à la personne, et seulement à elle. */
@Component({
  selector: 'kiwibi-output',
  imports: [TranslatePipe],
  host: { class: 'kb-proposal', role: 'group', '[attr.aria-label]': 'groupLabel()' },
  template: `
    @let card = output();
    @if (card.kind === 'excel') {
      <p class="small text-secondary mb-1"><i class="bi bi-file-earmark-spreadsheet me-1" aria-hidden="true"></i>{{ 'Fichier Excel' | translate }}</p>
      <p class="mb-1 text-break"><strong>{{ card.name }}</strong></p>
      <p class="small text-secondary mb-2">{{ rows() }}</p>
      @if (card.available) {
        @if (error(); as message) {
          <p class="kb-alert mb-2" role="alert">{{ message }}</p>
        }
        <button type="button" class="btn btn-sm btn-primary" [disabled]="busy()" (click)="download()">
          <i class="bi bi-download me-1" aria-hidden="true"></i>{{ 'Télécharger' | translate }}
        </button>
      } @else {
        <p class="text-secondary mb-0">{{ "Ce fichier a été effacé : il ne se garde qu'un jour. Redemandez-le à Kiwa." | translate }}</p>
      }
    } @else {
      <p class="small text-secondary mb-1"><i class="bi bi-envelope me-1" aria-hidden="true"></i>{{ 'E-mail' | translate }}</p>
      <p class="mb-1 text-break"><strong>{{ card.name }}</strong></p>
      @if (card.sent) {
        <p class="mb-0 text-break" role="status"><i class="bi bi-check-circle me-1" aria-hidden="true"></i>{{ sentLine() }}</p>
      } @else {
        <p class="kb-alert mb-0" role="alert">{{ "L'e-mail n'est pas parti. Réessayez plus tard." | translate }}</p>
      }
    }
  `,
})
export class OutputCard {
  readonly output = input.required<Output>();

  private readonly assistant = inject(Assistant);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly groupLabel = computed(() =>
    this.output().kind === 'excel' ? t('Fichier Excel : {{name}}', { name: this.output().name }) : t('E-mail : {{name}}', { name: this.output().name }),
  );
  protected readonly rows = computed(() => {
    const rows = this.output().rows;
    return rows === 1 ? t('1 ligne') : t('{{count}} lignes', { count: rows.toLocaleString(locale()) });
  });
  protected readonly sentLine = computed(() => {
    const { sentTo, attached } = this.output();
    return attached ? t('Envoyé à {{address}}, avec le fichier.', { address: sentTo }) : t('Envoyé à {{address}}.', { address: sentTo });
  });

  protected async download(): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      await this.assistant.download(this.output());
    } catch (error) {
      this.error.set(errorMessage(await fileError(error)));
    } finally {
      this.busy.set(false);
    }
  }
}
