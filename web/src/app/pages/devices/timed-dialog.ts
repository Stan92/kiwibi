import { Component, OnInit, computed, signal } from '@angular/core';
import { Order, Values, summary } from '../../core/catalog';
import { durationText, durations, maxMinutes, timedStart } from '../../core/timed';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';
import { OrderFields } from './order-fields';
import { TranslatePipe } from '@ngx-translate/core';
import { mark } from '../../core/translation';

/** Donner un réglage pour une durée : lequel, quelle valeur, combien de temps. Kiwibi remettra ensuite la valeur d'avant. */
@Component({
  imports: [DialogFrame, OrderFields, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="heading | translate" [label]="'Envoyer' | translate" [busy]="busy()" [error]="error()" (save)="save()" (cancel)="close()">
      <div class="d-grid gap-3">
        @if (orders.length > 1) {
          <div>
            <label class="form-label" for="timed-order">{{ 'Réglage' | translate }}</label>
            <select #list id="timed-order" class="form-select" (change)="choose(list.value)">
              @for (one of orders; track one.code) {
                <option [value]="one.code" [selected]="one.code === code()">{{ one.name }}</option>
              }
            </select>
          </div>
        }
        @if (order(); as chosen) {
          <kiwibi-order-fields prefix="timed" [order]="chosen" [(values)]="values" />
        }
        <div class="row g-3">
          <div class="col-7">
            <label class="form-label" for="timed-duration">{{ 'Pendant' | translate }}</label>
            <select #length id="timed-duration" class="form-select" (change)="pick(length.value)">
              @for (minutes of durations; track minutes) {
                <option [value]="minutes" [selected]="!custom() && minutes === chosen()">{{ durationText(minutes) }}</option>
              }
              <option value="" [selected]="custom()">{{ 'Autre durée' | translate }}</option>
            </select>
          </div>
          @if (custom()) {
            <div class="col-5">
              <label class="form-label" for="timed-minutes">{{ 'Minutes' | translate }}</label>
              <input
                #typed id="timed-minutes" type="number" inputmode="numeric" class="form-control" min="1" [max]="maxMinutes"
                [value]="chosen()" (input)="chosen.set(+typed.value)"
              />
            </div>
          }
        </div>
        <p class="form-text mt-0 mb-0">{{ "Ensuite, Kiwibi remettra « {{before}} », sauf si ce réglage a changé entre-temps. Si l'appareil est hors ligne à ce moment-là, Kiwibi réessaie pendant 10 minutes, puis vous prévient." | translate: { before: before() } }}</p>
      </div>
    </kiwibi-dialog>
  `,
})
export class TimedDialog extends DialogBase implements OnInit {
  heading: string = mark('Pour une durée');
  /** Les réglages proposés, chacun avec sa valeur en vigueur. */
  orders: Order[] = [];
  current: Record<string, Values> = {};
  /** Envoie la commande ; une erreur reste affichée dans la fenêtre. */
  action!: (order: Order, data: Values, minutes: number) => Promise<unknown>;

  protected readonly durations = durations;
  protected readonly durationText = durationText;
  protected readonly maxMinutes = maxMinutes;

  protected readonly code = signal('');
  protected readonly order = computed(() => this.orders.find((o) => o.code === this.code()) ?? null);
  protected readonly values = signal<Values>({});
  protected readonly chosen = signal(60);
  protected readonly custom = signal(false);
  protected readonly before = computed(() => {
    const order = this.order();
    return order ? summary(order, this.current[order.code] ?? {}) : '';
  });

  ngOnInit(): void {
    this.choose(this.orders[0]?.code ?? '');
  }

  protected choose(code: string): void {
    this.code.set(code);
    const order = this.order();
    this.values.set(order ? timedStart(order, this.current[order.code] ?? null) ?? {} : {});
  }

  protected pick(value: string): void {
    this.custom.set(!value);
    if (value) this.chosen.set(+value);
  }

  protected save(): Promise<void> {
    return this.run(() => this.action(this.order()!, this.values(), this.chosen()));
  }
}
