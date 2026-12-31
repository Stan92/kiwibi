import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { Absence, absenceLines, pastText } from '../../core/absence';
import { Catalog } from '../../core/catalog';
import { Clock } from '../../core/clock';
import { errorMessage } from '../../core/errors';
import { latest } from '../../core/latest';
import { Toasts } from '../../core/toasts';
import { t } from '../../core/translation';
import { Visits } from '../../core/visits';

/** « Pendant votre absence » : seulement au retour, et seulement s'il s'est passé quelque chose. */
@Component({
  selector: 'kiwibi-absence',
  imports: [RouterLink, TranslatePipe],
  template: `
    @if (absence(); as away) {
      <section class="card kb-state-card away" aria-labelledby="away-title">
        <div class="kb-state-head">
          <div class="flex-grow-1">
            <h2 class="h3 mb-0" id="away-title">{{ 'Pendant votre absence' | translate }}</h2>
            <span class="small text-secondary">{{ since() }}</span>
          </div>
          <button type="button" class="btn btn-plain" [disabled]="busy()" (click)="dismiss()">{{ 'Vu' | translate }}</button>
        </div>
        <ul>
          @for (line of lines(); track line.key) {
            <li>
              <i class="bi {{ line.icon }}" aria-hidden="true"></i>
              <div class="kb-shrink">
                <a class="d-block text-break" [routerLink]="line.link" [queryParams]="line.params">{{ line.title }}</a>
                <span class="small text-secondary text-break">{{ line.detail }}</span>
              </div>
            </li>
          }
          @if (away.others) {
            <li class="small text-secondary">{{ away.others > 1 ? ('Et {{count}} autres choses moins importantes.' | translate: { count: away.others }) : ('Et une autre chose moins importante.' | translate) }}</li>
          }
        </ul>
      </section>
    }
  `,
})
export class AbsenceCard {
  private readonly http = inject(HttpClient);
  private readonly catalog = inject(Catalog);
  private readonly clock = inject(Clock);
  private readonly toasts = inject(Toasts);
  private readonly visits = inject(Visits);

  // Après chaque visite notée : c'est elle qui dit au serveur que la personne est revenue.
  private readonly resource = httpResource<Absence | null>(() => (this.visits.noted() ? { url: '/api/me/absence' } : undefined));
  private readonly answer = latest(this.resource);
  private readonly dismissed = signal<string | null>(null);
  protected readonly busy = signal(false);

  /** Une absence dite « Vue » ne revient pas ; la suivante, si. */
  protected readonly absence = computed(() => {
    // Réponse vide : plus rien à montrer, même si une réponse précédente l'était.
    const now = this.resource.hasValue() ? this.resource.value() : this.answer();
    return now && now.to !== this.dismissed() ? now : null;
  });
  protected readonly since = computed(() => t('Depuis : {{date}}', { date: pastText(this.absence()?.from ?? '', this.clock.now()) }));
  protected readonly lines = computed(() => {
    const away = this.absence();
    return away ? absenceLines(away, (device) => this.catalog.of(device), this.clock.now()) : [];
  });

  protected async dismiss(): Promise<void> {
    const away = this.absence();
    this.busy.set(true);
    try {
      await firstValueFrom(this.http.delete('/api/me/absence'));
      this.dismissed.set(away?.to ?? null);
    } catch (error) {
      this.toasts.failure(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }
}
