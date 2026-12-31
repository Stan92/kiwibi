import { HttpClient, httpResource } from '@angular/common/http';
import { Component, inject, linkedSignal, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { errorMessage } from '@kiwibi/core/errors';
import { latest } from '@kiwibi/core/latest';
import { Toasts } from '@kiwibi/core/toasts';
import { t } from '@kiwibi/core/translation';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';

interface Welcome {
  /** Jours sans carte vue avant l'e-mail d'aide et la liste « À accompagner ». */
  helpAfterDays: number;
}

/** Le délai de l'accueil des nouveaux comptes, le même pour tous. Dans « Paramètres », réservée aux super administrateurs. */
@Component({
  selector: 'kiwibi-welcome-settings',
  imports: [FormsModule, TranslatePipe],
  template: `
    <section class="card" aria-labelledby="welcome-title">
      <div class="card-header kb-head"><h2 class="h3 mb-0" id="welcome-title">{{ 'Accueil des nouveaux comptes' | translate }}</h2></div>
      <form class="card-body pt-0" (submit)="$event.preventDefault(); save()">
        <p class="small text-secondary">
          {{ "Un compte dont aucune carte ne s'est connectée après ce délai reçoit un e-mail d'aide, une seule fois. Il est envoyé à son super administrateur." | translate }}
        </p>
        @if (days(); as value) {
          <div class="row g-3 align-items-end">
            <div class="col-sm-6 col-lg-4">
              <label class="form-label" for="welcome-days">{{ 'Délai avant l\\'e-mail d\\'aide (jours)' | translate }}</label>
              <input
                class="form-control" type="number" inputmode="numeric" min="1" max="30" step="1" id="welcome-days" name="days"
                [disabled]="saving()" [ngModel]="value" (ngModelChange)="days.set(+$event)"
              />
            </div>
            <div class="col-auto">
              <button type="submit" class="btn btn-primary" [disabled]="saving()">{{ 'Enregistrer' | translate }}</button>
            </div>
          </div>
        } @else {
          <p class="text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
        }
        @if (error(); as message) { <p class="text-danger mt-3 mb-0" role="alert">{{ message }}</p> }
      </form>
    </section>
  `,
})
export class WelcomeSettings {
  private readonly http = inject(HttpClient);
  private readonly toasts = inject(Toasts);
  private readonly resource = httpResource<Welcome>(() => '/api/welcome');
  private readonly welcome = latest(this.resource);
  /** Celui de la base, jusqu'à ce que la personne le change. */
  protected readonly days = linkedSignal(() => this.welcome()?.helpAfterDays ?? null);
  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);

  protected async save(): Promise<void> {
    const helpAfterDays = this.days();
    if (helpAfterDays === null || this.saving()) return;
    this.saving.set(true);
    this.error.set(null);
    try {
      await firstValueFrom(this.http.put('/api/welcome', { helpAfterDays }));
      this.resource.reload();
      this.toasts.success(t('Délai enregistré.'));
    } catch (error) {
      this.error.set(errorMessage(error));
    } finally {
      this.saving.set(false);
    }
  }
}
