import { Component, computed, input, model } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateField, dayOf } from './date-field';
import { TimeField } from './time-field';
import { t } from '../core/translation';

/**
 * Un jour et une heure, avec le calendrier et le sélecteur d'heure de ngx-bootstrap (<see cref="DateField"/>,
 * <see cref="TimeField"/>). Vide : aucune date choisie ; une heure seule vaut pour aujourd'hui.
 */
@Component({
  selector: 'kiwibi-date-time',
  imports: [DateField, FormsModule, TimeField],
  template: `
    <div class="kb-date-time">
      <kiwibi-date [fieldId]="fieldId()" [minDate]="minDate()" [value]="day()" (valueChange)="pickDay($event)" />
      <kiwibi-time [label]="hourLabel()" [ngModel]="time()" (ngModelChange)="pickTime($event)" />
    </div>
  `,
})
export class DateTimeField {
  /** L'identifiant du champ du jour, pour son étiquette. */
  readonly fieldId = input.required<string>();
  /** Le nom de l'heure pour un lecteur d'écran : « fin »… */
  readonly timeLabel = input('');
  readonly minDate = input<Date | undefined>(undefined);
  readonly value = model<Date | null>(null);

  protected readonly hourLabel = computed(() => t('Heure, {{name}}', { name: this.timeLabel() }));
  protected readonly day = computed(() => dayOf(this.value()));
  protected readonly time = computed(() => {
    const value = this.value();
    return value ? `${String(value.getHours()).padStart(2, '0')}:${String(value.getMinutes()).padStart(2, '0')}` : '';
  });

  /** Le jour change ; l'heure reste (midi s'il n'y en avait pas). */
  protected pickDay(day: string): void {
    if (!day) return this.value.set(null);
    const [hours, minutes] = (this.time() || '12:00').split(':').map(Number);
    this.value.set(new Date(`${day}T${String(hours).padStart(2, '0')}:${String(minutes).padStart(2, '0')}`));
  }

  /** L'heure change ; le jour reste (aujourd'hui s'il n'y en avait pas). */
  protected pickTime(time: string): void {
    if (!time) return;
    this.value.set(new Date(`${this.day() || dayOf(new Date())}T${time}`));
  }
}
