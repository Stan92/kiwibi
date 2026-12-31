import { HttpClient } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { Park } from '../../core/park';
import { nextMorning, pauseText } from '../../core/pauses';
import { DateTimeField } from '../../shared/date-time-field';
import { DialogBase } from '../../shared/dialog-base';

/** Tout mettre en pause : un appui sur une durée suffit. Une date demande d'abord laquelle. */
@Component({
  imports: [DateTimeField, TranslatePipe],
  template: `
    <div class="modal-header">
      <h2 class="modal-title h3" id="dialog-title">{{ 'Tout mettre en pause' | translate }}</h2>
      <button type="button" class="btn-close" [attr.aria-label]="'Fermer' | translate" (click)="close()"></button>
    </div>
    <div class="modal-body d-grid gap-3">
      @if (park.places(); as places) {
        @if (places.length > 1) {
          <div>
            <label class="form-label" for="pause-place">{{ 'Où ?' | translate }}</label>
            <select #where id="pause-place" class="form-select" (change)="place.set(where.value)">
              <option value="">{{ 'Tous mes lieux' | translate }}</option>
              @for (one of places; track one.id) {
                <option [value]="one.id">{{ one.name }}</option>
              }
            </select>
          </div>
        }
      }
      <div class="kb-choices">
        <button type="button" [disabled]="busy()" (click)="pause(hour())">
          <i class="bi kb-step if bi-clock" aria-hidden="true"></i>
          <span><strong>{{ 'Pendant une heure' | translate }}</strong><span class="detail">{{ text(hour()) }}</span></span>
        </button>
        <button type="button" [disabled]="busy()" (click)="pause(morning)">
          <i class="bi kb-step if bi-sunrise" aria-hidden="true"></i>
          <span><strong>{{ "Jusqu'au matin" | translate }}</strong><span class="detail">{{ text(morning) }}</span></span>
        </button>
        <button type="button" [disabled]="busy()" [attr.aria-expanded]="dated()" (click)="dated.set(!dated())">
          <i class="bi kb-step if bi-calendar3" aria-hidden="true"></i>
          <span><strong>{{ "Jusqu'à une date…" | translate }}</strong><span class="detail">{{ '30 jours au plus' | translate }}</span></span>
        </button>
      </div>
      @if (dated()) {
        <div>
          <label class="form-label" for="pause-until">{{ "Jusqu'au" | translate }}</label>
          <kiwibi-date-time fieldId="pause-until" [timeLabel]="'fin' | translate" [minDate]="today" [(value)]="until" />
          <button type="button" class="btn btn-primary w-100 mt-3" [disabled]="busy() || !until()" (click)="pause(until()!)">{{ 'Mettre en pause' | translate }}</button>
        </div>
      }
      @if (error(); as message) {
        <div class="kb-alert" role="alert"><i class="bi bi-exclamation-triangle" aria-hidden="true"></i>{{ message }}</div>
      }
      <p class="kb-hint mb-0">
        <i class="bi bi-info-circle" aria-hidden="true"></i>
        <span>{{ "Rien ne se déclenchera ni ne partira à l'heure prévue." | translate }} <strong>{{ 'Les alertes continuent,' | translate }}</strong> {{ 'et ce qui a déjà commencé se termine.' | translate }}</span>
      </p>
    </div>
  `,
})
export class PauseDialog extends DialogBase {
  private readonly http = inject(HttpClient);
  protected readonly park = inject(Park);
  protected readonly place = signal('');
  protected readonly dated = signal(false);
  protected readonly today = new Date();
  protected readonly morning = nextMorning(this.today);
  /** Une semaine, pour commencer. */
  protected readonly until = signal<Date | null>(
    new Date(this.today.getFullYear(), this.today.getMonth(), this.today.getDate() + 7, 7));
  protected readonly hour = signal(new Date(this.today.getTime() + 3_600_000));

  protected text(until: Date): string {
    return pauseText(until, this.today);
  }

  protected pause(until: Date): Promise<void> {
    return this.run(() => firstValueFrom(this.http.put('/api/pauses', { placeId: this.place() || null, until: until.toISOString() })));
  }
}
