import { Component, computed, input, model } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { Order, OrderParameter, Values, weekDays } from '../../core/catalog';
import { fullIntensity, readColor } from '../../core/elements';
import { DrawingAsk, DrawingDraft } from './drawing-ask';
import { DrawingPad } from './drawing-pad';
import { StationList } from './station-list';
import { t } from '../../core/translation';

/** Les champs à remplir pour un ordre, d'après sa description. Le formulaire et son bouton sont autour. */
@Component({
  selector: 'kiwibi-order-fields',
  imports: [DrawingAsk, DrawingPad, StationList, TranslatePipe],
  templateUrl: './order-fields.html',
  host: { class: 'kb-fields' },
})
export class OrderFields {
  /** L'ordre, avec les choix propres à la carte. */
  readonly order = input.required<Order>();
  readonly values = model.required<Values>();
  /** Le début des identifiants : deux formulaires d'une même page ne doivent pas avoir les mêmes. */
  readonly prefix = input.required<string>();
  /** L'appareil, pour qu'une IA puisse proposer un dessin. */
  readonly device = input<string | null>(null);

  protected readonly weekDays = weekDays;
  protected readonly optional = computed(() => t(' (facultatif)'));

  /** Une couleur, sans « # » et à pleine intensité : la carte en garde la teinte. */
  protected setColor(parameter: OrderParameter, value: string): void {
    const color = readColor(value);
    if (color) this.set(parameter, fullIntensity(color));
  }

  protected set(parameter: OrderParameter, value: string): void {
    this.values.update((values) => ({ ...values, [parameter.code]: value }));
  }

  /** Le dessin proposé prend la feuille ; sa légende, le champ « caption » s'il y en a un. */
  protected drawn(parameter: OrderParameter, { drawing, caption }: DrawingDraft): void {
    this.set(parameter, drawing);
    const label = this.order().parameters.find((p) => p.code === 'caption');
    if (caption && label) this.set(label, caption);
  }

  protected hasDay(parameter: OrderParameter, index: number): boolean {
    return (this.values()[parameter.code] ?? '').includes(`${index + 1}`);
  }

  protected toggleDay(parameter: OrderParameter, index: number): void {
    const day = `${index + 1}`;
    const days = this.values()[parameter.code] ?? '';
    this.set(parameter, this.hasDay(parameter, index) ? days.replace(day, '') : [...days, day].sort().join(''));
  }
}
