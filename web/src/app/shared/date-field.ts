import { TranslatePipe } from '@ngx-translate/core';
import { Component, computed, effect, inject, input, model, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { defineLocale, frLocale } from 'ngx-bootstrap/chronos';
import { language } from '../core/locale';
import { BsDatepickerConfig, BsDatepickerDirective, BsDatepickerInputDirective, BsLocaleService } from 'ngx-bootstrap/datepicker';

defineLocale('fr', frLocale);

/** Le format d'une date tapée : à l'américaine en anglais (mois, jour, année). */
export const typedDate = computed(() => (language() === 'en' ? 'MM/DD/YYYY' : 'DD/MM/YYYY'));

/** Le calendrier de ngx-bootstrap, réglé une fois pour tout Kiwibi ; il change avec la langue. */
export const calendar = computed<Partial<BsDatepickerConfig>>(() => ({
  containerClass: 'theme-kiwibi', dateInputFormat: typedDate(), showWeekNumbers: false, adaptivePosition: true, isAnimated: false,
}));

/** Les noms des mois et des jours du calendrier suivent la langue. À appeler dans un contexte d'injection. */
export function calendarLanguage(): void {
  const locales = inject(BsLocaleService);
  effect(() => locales.use(language()));
}

/** « 2026-12-24 », à l'heure de ce navigateur ; vide pour une date absente ou fausse. */
export const dayOf = (date: Date | null | undefined): string =>
  date && !Number.isNaN(date.getTime())
    ? `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`
    : '';

/** Un jour, « 2026-12-24 », choisi dans le calendrier de ngx-bootstrap ou tapé « 24/12/2026 ». */
@Component({
  selector: 'kiwibi-date',
  imports: [TranslatePipe, BsDatepickerDirective, BsDatepickerInputDirective, FormsModule],
  template: `
    <input
      type="text" class="form-control" [id]="fieldId()" [placeholder]="'jj/mm/aaaa' | translate" autocomplete="off"
      bsDatepicker [bsConfig]="calendar()" [minDate]="minDate()" [ngModel]="date()" (ngModelChange)="pick($event)"
    />
  `,
})
export class DateField {
  readonly fieldId = input.required<string>();
  readonly minDate = input<Date | undefined>(undefined);
  readonly value = model('');

  protected readonly calendar = calendar;

  constructor() {
    calendarLanguage();
  }

  /** Calculée une fois par changement : une nouvelle date à chaque rafraîchissement relancerait le calendrier sans fin. */
  protected readonly date = computed(() => (this.value() ? new Date(`${this.value()}T00:00`) : undefined));

  private readonly picker = viewChild.required(BsDatepickerDirective);

  /**
   * Il annonce aussi la valeur qu'on vient de lui donner : seul un changement compte.
   * Un texte qui n'est pas une date vide le champ, au lieu d'y laisser « Invalid date ».
   */
  protected pick(date: Date | null | undefined): void {
    if (date && Number.isNaN(date.getTime())) this.picker().bsValue = undefined;
    const day = dayOf(date);
    if (day !== this.value()) this.value.set(day);
  }
}
