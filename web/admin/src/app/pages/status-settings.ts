import { HttpClient, httpResource } from '@angular/common/http';
import { Component, inject, linkedSignal, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { errorMessage } from '@kiwibi/core/errors';
import { latest } from '@kiwibi/core/latest';
import { Toasts } from '@kiwibi/core/toasts';
import { t } from '@kiwibi/core/translation';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';

interface StatusRules {
  /** Au-delà de ce nombre de secondes, une réponse est lente. */
  slowSeconds: number;
  /** Autant de vérifications de suite sans réponse : en panne. */
  failures: number;
}

/** Les seuils de la page d'état publique. Dans « Paramètres », réservée aux super administrateurs. */
@Component({
  selector: 'kiwibi-status-settings',
  imports: [FormsModule, TranslatePipe],
  template: `
    <section class="card" aria-labelledby="status-title">
      <div class="card-header kb-head">
        <h2 class="h3 mb-0" id="status-title">{{ "Page d'état publique" | translate }}</h2>
        <a class="btn btn-plain ms-auto" href="/status/" target="_blank" rel="noopener">{{ 'Voir la page' | translate }}</a>
      </div>
      <form class="card-body pt-0" (submit)="$event.preventDefault(); save()">
        <p class="small text-secondary">
          {{ "Chaque service est vérifié toutes les minutes. Une seule mauvaise réponse ne compte pas ; deux sur trois, il est dit « perturbé ». Vos annonces d'incident et de maintenance y paraissent aussi." | translate }}
        </p>
        @if (rules(); as value) {
          <div class="row g-3">
            <div class="col-sm-6">
              <label class="form-label" for="status-slow">{{ 'Réponse lente au-delà de (secondes)' | translate }}</label>
              <input class="form-control" type="number" inputmode="numeric" min="1" max="9" step="1" id="status-slow" name="slow"
                [disabled]="saving()" [ngModel]="value.slowSeconds" (ngModelChange)="change({ slowSeconds: +$event })" />
            </div>
            <div class="col-sm-6">
              <label class="form-label" for="status-failures">{{ 'En panne après (vérifications de suite sans réponse)' | translate }}</label>
              <input class="form-control" type="number" inputmode="numeric" min="2" max="10" step="1" id="status-failures" name="failures"
                [disabled]="saving()" [ngModel]="value.failures" (ngModelChange)="change({ failures: +$event })" />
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
export class StatusSettings {
  private readonly http = inject(HttpClient);
  private readonly toasts = inject(Toasts);
  private readonly resource = httpResource<StatusRules>(() => '/api/status-rules');
  private readonly stored = latest(this.resource);
  /** Ceux de la base, jusqu'à ce que la personne les change. */
  protected readonly rules = linkedSignal(() => this.stored() ?? null);
  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);

  protected change(part: Partial<StatusRules>): void {
    this.rules.update((rules) => (rules ? { ...rules, ...part } : rules));
  }

  protected async save(): Promise<void> {
    const rules = this.rules();
    if (!rules || this.saving()) return;
    this.saving.set(true);
    this.error.set(null);
    try {
      await firstValueFrom(this.http.put('/api/status-rules', rules));
      this.resource.reload();
      this.toasts.success(t("Seuils de la page d'état enregistrés."));
    } catch (error) {
      this.error.set(errorMessage(error));
    } finally {
      this.saving.set(false);
    }
  }
}
