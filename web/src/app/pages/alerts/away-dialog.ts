import { HttpClient } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { AlertRule } from '../../core/alerts';
import { nextMorning } from '../../core/pauses';
import { comingText } from '../../core/schedules';
import { thisEvening } from '../../core/silence';
import { DateTimeField } from '../../shared/date-time-field';
import { DialogBase } from '../../shared/dialog-base';

/** « Personne à la maison » : un appui sur le retour prévu suffit. Une date demande d'abord laquelle. */
@Component({
  imports: [DateTimeField, TranslatePipe],
  template: `
    <div class="modal-header">
      <h2 class="modal-title h3" id="dialog-title">{{ 'Personne à la maison' | translate }}</h2>
      <button type="button" class="btn-close" [attr.aria-label]="'Fermer' | translate" (click)="close()"></button>
    </div>
    <div class="modal-body d-grid gap-3">
      <p class="mb-0">{{ 'Quand quelqu\\'un sera-t-il de retour ?' | translate }}</p>
      <div class="kb-choices">
        @if (evening; as at) {
          <button type="button" [disabled]="busy()" (click)="leave(at)">
            <i class="bi kb-step if bi-sunset" aria-hidden="true"></i>
            <span><strong>{{ 'Ce soir' | translate }}</strong><span class="detail">{{ text(at) }}</span></span>
          </button>
        }
        <button type="button" [disabled]="busy()" (click)="leave(morning)">
          <i class="bi kb-step if bi-sunrise" aria-hidden="true"></i>
          <span><strong>{{ 'Demain matin' | translate }}</strong><span class="detail">{{ text(morning) }}</span></span>
        </button>
        <button type="button" [disabled]="busy()" [attr.aria-expanded]="dated()" (click)="dated.set(!dated())">
          <i class="bi kb-step if bi-calendar3" aria-hidden="true"></i>
          <span><strong>{{ 'Choisir une date…' | translate }}</strong></span>
        </button>
      </div>
      @if (dated()) {
        <div>
          <label class="form-label" for="away-until">{{ 'De retour le' | translate }}</label>
          <kiwibi-date-time fieldId="away-until" [timeLabel]="'retour' | translate" [minDate]="today" [(value)]="until" />
          <button type="button" class="btn btn-primary w-100 mt-3" [disabled]="busy() || !until()" (click)="leave(until()!)">{{ 'Enregistrer' | translate }}</button>
        </div>
      }
      @if (error(); as message) {
        <div class="kb-alert" role="alert"><i class="bi bi-exclamation-triangle" aria-hidden="true"></i>{{ message }}</div>
      }
      <p class="kb-hint mb-0">
        <i class="bi bi-info-circle" aria-hidden="true"></i>
        <span>{{ 'Kiwibi ne préviendra pas en attendant. La surveillance reprend toute seule.' | translate }}</span>
      </p>
    </div>
  `,
})
export class AwayDialog extends DialogBase {
  rule!: AlertRule;

  private readonly http = inject(HttpClient);
  protected readonly dated = signal(false);
  protected readonly today = new Date();
  protected readonly evening = thisEvening(this.today);
  /** Le matin suivant ; après minuit, celui du lendemain, comme l'annonce le bouton. */
  protected readonly morning = nextMorning(new Date(this.today.getFullYear(), this.today.getMonth(), this.today.getDate(), 12));
  protected readonly until = signal<Date | null>(new Date(this.today.getFullYear(), this.today.getMonth(), this.today.getDate() + 7, 12));

  protected text(at: Date): string {
    return comingText(at, this.today);
  }

  protected leave(until: Date): Promise<void> {
    return this.run(() => firstValueFrom(this.http.put(`/api/alert-rules/${this.rule.id}/away`, { until: until.toISOString() })));
  }
}
