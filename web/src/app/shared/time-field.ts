import { language } from '../core/locale';
import { Component, ElementRef, computed, afterNextRender, forwardRef, inject, input, signal } from '@angular/core';
import { ControlValueAccessor, FormsModule, NG_VALUE_ACCESSOR } from '@angular/forms';
import { TimepickerComponent } from 'ngx-bootstrap/timepicker';
import { t } from '../core/translation';

/**
 * Une heure, « 08:30 », avec le sélecteur de ngx-bootstrap : heures et minutes sur 24 heures. Vide : pas d'heure.
 * S'emploie avec un formulaire (formControlName) ou ngModel.
 */
@Component({
  selector: 'kiwibi-time',
  imports: [FormsModule, TimepickerComponent],
  providers: [{ provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => TimeField), multi: true }],
  host: { role: 'group', '[attr.aria-label]': 'label()', class: 'kb-time' },
  template: `
    <timepicker [showMeridian]="meridian()" [showSpinners]="false" [disabled]="disabled()" [ngModel]="date()" (ngModelChange)="pick($event)" />
  `,
})
export class TimeField implements ControlValueAccessor {
  /** En anglais américain : 10:00 PM. */
  protected readonly meridian = computed(() => language() === 'en');
  /** Le nom du groupe pour un lecteur d'écran : « Heure du bulletin »… */
  readonly label = input.required<string>();

  protected readonly date = signal<Date | null>(null);
  protected readonly disabled = signal(false);
  private changed: (value: string) => void = () => undefined;
  private touched: () => void = () => undefined;

  constructor() {
    // Les champs de ngx-bootstrap s'annoncent « hours » et « minutes », sans réglage possible.
    const host = inject(ElementRef<HTMLElement>).nativeElement as HTMLElement;
    afterNextRender(() => {
      const [hours, minutes] = host.querySelectorAll('input');
      hours?.setAttribute('aria-label', t('Heures'));
      minutes?.setAttribute('aria-label', t('Minutes'));
    });
  }

  writeValue(value: string | null): void {
    const [hours, minutes] = (value ?? '').split(':').map(Number);
    this.date.set(value ? new Date(2000, 0, 1, hours, minutes) : null);
  }

  registerOnChange(changed: (value: string) => void): void {
    this.changed = changed;
  }

  registerOnTouched(touched: () => void): void {
    this.touched = touched;
  }

  setDisabledState(disabled: boolean): void {
    this.disabled.set(disabled);
  }

  /** Une heure incomplète vaut « pas d'heure ». Il annonce aussi la valeur qu'on vient de lui donner. */
  protected pick(date: Date | null | undefined): void {
    const value = date && !Number.isNaN(date.getTime())
      ? `${String(date.getHours()).padStart(2, '0')}:${String(date.getMinutes()).padStart(2, '0')}`
      : '';
    const before = this.date();
    const known = before ? `${String(before.getHours()).padStart(2, '0')}:${String(before.getMinutes()).padStart(2, '0')}` : '';
    if (value === known) return;
    this.date.set(date && value ? date : null);
    this.changed(value);
    this.touched();
  }
}
