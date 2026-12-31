import { HttpClient, httpResource } from '@angular/common/http';
import { Component, inject, linkedSignal, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { errorMessage } from '@kiwibi/core/errors';
import { latest } from '@kiwibi/core/latest';
import { Toasts } from '@kiwibi/core/toasts';
import { t } from '@kiwibi/core/translation';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';

interface SandboxLimits {
  /** Espaces d'essai ouverts en même temps ; au-delà, le bac à sable est complet. */
  maxSpaces: number;
  /** Questions à Kiwa par espace, sur toute sa vie (24 heures). */
  questionsPerSpace: number;
  /** Questions à Kiwa de tous les espaces dans le mois, payées avec la clé de l'administration. */
  monthlyQuestions: number;
}

/** Les limites du bac à sable, les mêmes pour tous. Dans « Paramètres », réservée aux super administrateurs. */
@Component({
  selector: 'kiwibi-sandbox-settings',
  imports: [FormsModule, TranslatePipe],
  template: `
    <section class="card" aria-labelledby="sandbox-title">
      <div class="card-header kb-head"><h2 class="h3 mb-0" id="sandbox-title">{{ 'Bac à sable' | translate }}</h2></div>
      <form class="card-body pt-0" (submit)="$event.preventDefault(); save()">
        <p class="small text-secondary">
          {{ "Un espace d'essai dure 24 heures. Kiwa y répond avec la clé d'IA de l'administration : ces limites en tiennent le coût. Zéro ferme le bac à sable, ou Kiwa dans les espaces." | translate }}
        </p>
        @if (limits(); as value) {
          <div class="row g-3">
            <div class="col-sm-6 col-lg-4">
              <label class="form-label" for="sandbox-spaces">{{ 'Espaces ouverts en même temps' | translate }}</label>
              <input class="form-control" type="number" inputmode="numeric" min="0" max="500" step="1" id="sandbox-spaces" name="spaces"
                [disabled]="saving()" [ngModel]="value.maxSpaces" (ngModelChange)="change({ maxSpaces: +$event })" />
            </div>
            <div class="col-sm-6 col-lg-4">
              <label class="form-label" for="sandbox-questions">{{ 'Questions à Kiwa par espace' | translate }}</label>
              <input class="form-control" type="number" inputmode="numeric" min="0" max="200" step="1" id="sandbox-questions" name="questions"
                [disabled]="saving()" [ngModel]="value.questionsPerSpace" (ngModelChange)="change({ questionsPerSpace: +$event })" />
            </div>
            <div class="col-sm-6 col-lg-4">
              <label class="form-label" for="sandbox-monthly">{{ 'Questions à Kiwa par mois, tous espaces' | translate }}</label>
              <input class="form-control" type="number" inputmode="numeric" min="0" max="100000" step="1" id="sandbox-monthly" name="monthly"
                [disabled]="saving()" [ngModel]="value.monthlyQuestions" (ngModelChange)="change({ monthlyQuestions: +$event })" />
            </div>
          </div>
          <button type="submit" class="btn btn-primary mt-3" [disabled]="saving()">{{ 'Enregistrer' | translate }}</button>
        } @else {
          <p class="text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
        }
        @if (error(); as message) { <p class="text-danger mt-3 mb-0" role="alert">{{ message }}</p> }
      </form>
    </section>
  `,
})
export class SandboxSettings {
  private readonly http = inject(HttpClient);
  private readonly toasts = inject(Toasts);
  private readonly resource = httpResource<SandboxLimits>(() => '/api/sandbox-limits');
  private readonly stored = latest(this.resource);
  /** Celles de la base, jusqu'à ce que la personne les change. */
  protected readonly limits = linkedSignal(() => this.stored() ?? null);
  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);

  protected change(part: Partial<SandboxLimits>): void {
    this.limits.update((limits) => (limits ? { ...limits, ...part } : limits));
  }

  protected async save(): Promise<void> {
    const limits = this.limits();
    if (!limits || this.saving()) return;
    this.saving.set(true);
    this.error.set(null);
    try {
      await firstValueFrom(this.http.put('/api/sandbox-limits', limits));
      this.resource.reload();
      this.toasts.success(t('Limites enregistrées.'));
    } catch (error) {
      this.error.set(errorMessage(error));
    } finally {
      this.saving.set(false);
    }
  }
}
