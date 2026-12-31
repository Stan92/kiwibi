import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, effect, inject } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { AlertPreference } from '../../core/alerts';
import { Options } from '../../core/options';
import { TimeField } from '../../shared/time-field';
import { Outcome, Sending } from './sending';
import { t } from '../../core/translation';
import { TranslatePipe } from '@ngx-translate/core';

/** « 22:00 », tel que le champ d'heure le donne ; vide : aucune heure. */
const timeOf = (text: string | null): string => text?.slice(0, 5) ?? '';
const textOf = (time: string): string | null => time || null;

/** Les heures où la personne connectée ne veut pas être dérangée : alertes et messages attendent. */
@Component({
  selector: 'kiwibi-alert-preferences',
  imports: [Outcome, ReactiveFormsModule, TimeField, TranslatePipe],
  host: { class: 'card', role: 'region', 'aria-labelledby': 'alert-preferences-title' },
  template: `
    <div class="card-header kb-head"><h2 class="h3 mb-0" id="alert-preferences-title">{{ 'Heures calmes' | translate }}</h2></div>
    <form class="card-body pt-0" [formGroup]="form" (ngSubmit)="save()">
      @if (resource.error()) {
        <p role="alert">
          {{ "Vos choix n'ont pas pu être lus." | translate }}
          <button type="button" class="btn btn-link p-0 align-baseline" (click)="resource.reload()">{{ 'Réessayer' | translate }}</button>
        </p>
      }
      <!-- Tant que les choix ne sont pas arrivés, rien ne se saisit : ils effaceraient ce qui vient d'être tapé. -->
      <fieldset [disabled]="!resource.hasValue()">
        <fieldset class="mb-3">
          <legend class="visually-hidden">{{ 'Heures calmes' | translate }}</legend>
          <div class="kb-times">
            <span class="form-label small" aria-hidden="true">{{ 'De' | translate }}</span>
            <kiwibi-time [label]="'Début des heures calmes' | translate" formControlName="quietFrom" />
            <span class="form-label small" aria-hidden="true">{{ 'à' | translate }}</span>
            <kiwibi-time [label]="'Fin des heures calmes' | translate" formControlName="quietTo" />
            @if (form.controls.quietFrom.value || form.controls.quietTo.value) {
              <button type="button" class="btn btn-plain" (click)="clear()">{{ 'Aucune' | translate }}</button>
            }
          </div>
          <div class="form-text">
            {{ 'Pendant ces heures, les e-mails et les notifications attendent. À la fin, vous recevez un seul résumé. Sans heures calmes, vous êtes prévenu à toute heure. Heure de {{zone}}.' | translate: { zone } }}
          </div>
          @if (form.controls.quietFrom.value && form.controls.quietTo.value) {
            @if (urgent().length) {
              <div class="kb-hint mt-3">
                <i class="bi bi-exclamation-triangle" aria-hidden="true"></i>
                <div>
                  {{ urgent().length === 1 ? ('Une règle urgente peut vous prévenir quand même :' | translate) : ('Des règles urgentes peuvent vous prévenir quand même :' | translate) }}
                  <ul class="mb-0 ps-3">
                    @for (name of urgent(); track $index) { <li class="text-break">{{ name }}</li> }
                  </ul>
                </div>
              </div>
            }
            <label class="form-check form-switch mt-3">
              <input type="checkbox" role="switch" class="form-check-input" formControlName="urgentAnytime" aria-describedby="urgent-help" />
              <span class="form-check-label">{{ 'Recevoir les alertes urgentes pendant ces heures' | translate }}</span>
            </label>
            <div class="form-text" id="urgent-help">
              {{ "Pour vous seulement. Elles suivent vos choix d'e-mail et de téléphone. Si votre téléphone est en « Ne pas déranger », il peut rester muet." | translate }}
            </div>
          }
        </fieldset>
        <kiwibi-outcome [error]="sending.error()" [done]="sending.done()" />
        <button type="submit" class="btn btn-primary" [disabled]="sending.busy()">{{ 'Enregistrer' | translate }}</button>
      </fieldset>
    </form>
  `,
})
export class AlertPreferences {
  private readonly http = inject(HttpClient);
  protected readonly options = inject(Options);
  protected readonly resource = httpResource<AlertPreference>(() => '/api/me/alerts');
  protected readonly form = inject(NonNullableFormBuilder).group({
    quietFrom: '', quietTo: '', urgentAnytime: true,
  });
  protected readonly urgent = computed(() => (this.resource.hasValue() ? this.resource.value().urgentRules : []));
  protected readonly sending = new Sending();
  /** Les heures calmes sont celles de l'endroit où se trouve ce navigateur. */
  protected readonly zone = Intl.DateTimeFormat().resolvedOptions().timeZone;

  constructor() {
    effect(() => {
      if (!this.resource.hasValue()) return;
      const { quietFrom, quietTo, urgentAnytime } = this.resource.value();
      this.form.setValue({ quietFrom: timeOf(quietFrom), quietTo: timeOf(quietTo), urgentAnytime });
    });
  }

  protected clear(): void {
    this.form.patchValue({ quietFrom: '', quietTo: '' });
  }

  protected save(): Promise<void> {
    const { quietFrom, quietTo, urgentAnytime } = this.form.getRawValue();
    return this.sending.run(
      () => firstValueFrom(this.http.put('/api/me/alerts', { quietFrom: textOf(quietFrom), quietTo: textOf(quietTo), timeZone: this.zone, urgentAnytime })),
      t('Choix enregistrés.'),
    );
  }
}
