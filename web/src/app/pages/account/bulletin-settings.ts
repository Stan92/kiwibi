import { HttpClient, httpResource } from '@angular/common/http';
import { Component, effect, inject } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { Bulletin } from '../../core/bulletin';
import { Options } from '../../core/options';
import { localZone } from '../../core/schedules';
import { TimeField } from '../../shared/time-field';
import { Outcome, Sending } from './sending';
import { dateFormat } from '../../core/locale';
import { mark, t } from '../../core/translation';
import { TranslatePipe } from '@ngx-translate/core';

/** À quel rythme la personne connectée reçoit son bulletin. Aucun tant qu'elle n'en demande pas. */
@Component({
  selector: 'kiwibi-bulletin-settings',
  imports: [Outcome, ReactiveFormsModule, TimeField, TranslatePipe],
  host: { class: 'card', role: 'region', 'aria-labelledby': 'bulletin-title' },
  template: `
    <div class="card-header kb-head"><h2 class="h3 mb-0" id="bulletin-title">{{ 'Bulletin' | translate }}</h2></div>
    <form class="card-body pt-0" [formGroup]="form" (ngSubmit)="save()">
      <p>{{ 'Un e-mail qui résume vos lieux : alertes, coupures, et mesures comparées à la période précédente.' | translate }}</p>
      @if (resource.error()) {
        <p role="alert">
          {{ "Votre choix n'a pas pu être lu." | translate }}
          <button type="button" class="btn btn-link p-0 align-baseline" (click)="resource.reload()">{{ 'Réessayer' | translate }}</button>
        </p>
      }
      @if (!options.mail()) {
        <p class="small text-secondary">{{ "L'envoi d'e-mails n'est pas réglé sur ce serveur : aucun bulletin ne partira." | translate }}</p>
      }
      <!-- Tant que le choix n'est pas arrivé, rien ne se saisit : il effacerait ce qui vient d'être choisi. -->
      <fieldset [disabled]="!resource.hasValue()">
        <div class="mb-3">
          <label class="form-label" for="bulletin-rhythm">{{ 'Le recevoir' | translate }}</label>
          <select class="form-select" id="bulletin-rhythm" formControlName="rhythm">
            <option value="never">{{ 'Jamais' | translate }}</option>
            <option value="daily">{{ 'Chaque jour' | translate }}</option>
            <option value="weekly">{{ 'Chaque semaine' | translate }}</option>
          </select>
        </div>
        @if (form.controls.rhythm.value !== 'never') {
          <div class="row g-3 mb-3">
            @if (form.controls.rhythm.value === 'weekly') {
              <div class="col">
                <label class="form-label" for="bulletin-day">{{ 'Jour' | translate }}</label>
                <select class="form-select" id="bulletin-day" formControlName="day">
                  @for (name of days; track name) {
                    <option [ngValue]="$index + 1">{{ name | translate }}</option>
                  }
                </select>
              </div>
            }
            <div class="col">
              <span class="form-label d-block" aria-hidden="true">{{ 'Heure' | translate }}</span>
              <kiwibi-time [label]="'Heure du bulletin' | translate" formControlName="time" />
            </div>
          </div>
          <p class="form-text">
            @if (form.controls.rhythm.value === 'daily') {
              {{ "Il n'est pas envoyé les jours où il n'y a rien à signaler." | translate }}
            } @else {
              {{ "Il part même s'il n'y a rien à signaler." | translate }}
            }
            @if (resource.hasValue() && resource.value().nextAt; as next) {
              {{ 'Prochain : {{date}}.' | translate: { date: moment().format(nextDate(next)) } }}
            }
          </p>
        }
        <kiwibi-outcome [error]="sending.error()" [done]="sending.done()" />
        <div class="d-flex flex-wrap gap-2">
          <button type="submit" class="btn btn-primary" [disabled]="sending.busy()">{{ 'Enregistrer' | translate }}</button>
          @if (options.mail()) {
            <button type="button" class="btn btn-plain" [disabled]="sending.busy()" (click)="sample()">{{ "M'envoyer un exemple" | translate }}</button>
          }
        </div>
      </fieldset>
    </form>
  `,
})
export class BulletinSettings {
  private readonly http = inject(HttpClient);
  protected readonly options = inject(Options);
  protected readonly resource = httpResource<Bulletin>(() => '/api/me/bulletin');
  protected readonly form = inject(NonNullableFormBuilder).group({ rhythm: 'never' as Bulletin['rhythm'], day: 1, time: '08:00' });
  protected readonly sending = new Sending();
  protected readonly moment = dateFormat({ weekday: 'long', day: 'numeric', month: 'long', hour: '2-digit', minute: '2-digit' });
  protected readonly days = [mark('Lundi'), mark('Mardi'), mark('Mercredi'), mark('Jeudi'), mark('Vendredi'), mark('Samedi'), mark('Dimanche')];

  constructor() {
    effect(() => {
      if (!this.resource.hasValue()) return;
      const { rhythm, day, time } = this.resource.value();
      this.form.setValue({ rhythm, day, time });
    });
  }

  protected nextDate(at: string): Date {
    return new Date(at);
  }

  protected save(): Promise<void> {
    return this.sending.run(async () => {
      await firstValueFrom(this.http.put('/api/me/bulletin', { ...this.form.getRawValue(), timeZone: localZone() }));
      this.resource.reload();
    }, t('Choix enregistré.'));
  }

  /** Sans rythme choisi, l'exemple est celui de la semaine. */
  protected sample(): Promise<void> {
    const { rhythm } = this.form.getRawValue();
    return this.sending.run(
      () => firstValueFrom(this.http.post('/api/me/bulletin/sample', { rhythm: rhythm === 'never' ? 'weekly' : rhythm })),
      t('Exemple envoyé à votre adresse.'),
    );
  }
}
