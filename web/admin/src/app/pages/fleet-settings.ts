import { HttpClient, httpResource } from '@angular/common/http';
import { Component, inject, linkedSignal, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { errorMessage } from '@kiwibi/core/errors';
import { FleetThresholds } from '@kiwibi/core/fleet';
import { latest } from '@kiwibi/core/latest';
import { Toasts } from '@kiwibi/core/toasts';
import { mark, t } from '@kiwibi/core/translation';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';

/** Les seuils de l'état du parc, communs à tous les comptes. Dans « Paramètres », réservée aux super administrateurs. */
@Component({
  selector: 'kiwibi-fleet-settings',
  imports: [FormsModule, TranslatePipe],
  template: `
    <section class="card" aria-labelledby="fleet-thresholds">
      <div class="card-header kb-head"><h2 class="h3 mb-0" id="fleet-thresholds">{{ 'Seuils vus par les clients' | translate }}</h2></div>
      <form class="card-body pt-0" (submit)="$event.preventDefault(); save()">
        <p class="small text-secondary">{{ "Les mêmes pour tous les comptes. Une carte absente ou à la batterie faible est un « problème » ; au-delà des autres seuils, elle est « à surveiller »." | translate }}</p>
        @if (limits(); as l) {
          <div class="row g-3">
            @for (field of fields; track field.key) {
              <div class="col-sm-6 col-lg-4">
                <label class="form-label" [for]="'fleet-' + field.key">{{ field.label | translate }}</label>
                <input
                  class="form-control" type="number" [attr.inputmode]="field.min < 0 ? 'text' : 'numeric'" [min]="field.min" [max]="field.max"
                  step="1" [id]="'fleet-' + field.key" [name]="field.key"
                  [disabled]="saving()" [ngModel]="l[field.key]" (ngModelChange)="set(field.key, $event)"
                />
              </div>
            }
          </div>
          @if (error(); as message) { <p class="text-danger mt-3 mb-0" role="alert">{{ message }}</p> }
          <button type="submit" class="btn btn-primary mt-3" [disabled]="saving()">{{ 'Enregistrer' | translate }}</button>
        } @else {
          <p class="text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
        }
      </form>
    </section>
  `,
})
export class FleetSettings {
  private readonly http = inject(HttpClient);
  private readonly toasts = inject(Toasts);
  private readonly resource = httpResource<{ thresholds: FleetThresholds }>(() => '/api/fleet');
  private readonly fleet = latest(this.resource);
  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly fields: { key: keyof FleetThresholds; label: string; min: number; max: number }[] = [
    { key: 'cutsPerDay', label: mark('Coupures en 24 heures'), min: 1, max: 1000 },
    { key: 'cutsPerWeek', label: mark('Coupures en 7 jours'), min: 1, max: 1000 },
    { key: 'onlinePercent', label: mark('Temps en ligne minimal (%)'), min: 1, max: 100 },
    { key: 'absentHours', label: mark('Absente après (heures)'), min: 1, max: 168 },
    { key: 'batteryPercent', label: mark('Batterie faible sous (%)'), min: 1, max: 100 },
    { key: 'crashesPerWeek', label: mark('Plantages en 7 jours'), min: 1, max: 1000 },
    { key: 'weakWifiDbm', label: mark('Wi-Fi faible sous (dBm)'), min: -100, max: -30 },
  ];

  /** Ceux de la base, jusqu'à ce que la personne les change. */
  protected readonly limits = linkedSignal(() => this.fleet()?.thresholds ?? null);

  protected set(key: keyof FleetThresholds, value: number): void {
    const current = this.limits();
    if (current) this.limits.set({ ...current, [key]: Number(value) });
  }

  protected async save(): Promise<void> {
    const wanted = this.limits();
    if (!wanted || this.saving()) return;
    this.saving.set(true);
    this.error.set(null);
    try {
      await firstValueFrom(this.http.put('/api/fleet/thresholds', wanted));
      this.resource.reload();
      this.toasts.success(t('Seuils enregistrés. Les clients les voient tout de suite.'));
    } catch (error) {
      this.error.set(errorMessage(error));
    } finally {
      this.saving.set(false);
    }
  }
}
