import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, input, output } from '@angular/core';
import { BsDropdownModule } from 'ngx-bootstrap/dropdown';
import { firstValueFrom } from 'rxjs';
import { Order, Values, summary } from '../../core/catalog';
import { elementKey } from '../../core/elements';
import { errorMessage } from '../../core/errors';
import { Schedule } from '../../core/schedules';
import { durationText, timedStart, untilText } from '../../core/timed';
import { Toasts } from '../../core/toasts';
import { Dialogs } from '../../shared/dialogs';
import { TimedDialog } from './timed-dialog';
import { TranslatePipe } from '@ngx-translate/core';
import { mark, t } from '../../core/translation';

/**
 * Sous un réglage, ou sur la carte d'une ampoule : ce qui est donné pour une durée, jusqu'à quand, avec « Arrêter
 * maintenant » et « Prolonger » ; sinon, de quoi en donner un.
 */
@Component({
  selector: 'kiwibi-timed',
  imports: [BsDropdownModule, TranslatePipe],
  template: `
    @for (row of rows(); track row.end.id) {
      <div class="kb-timed">
        <p class="mb-0" role="status">
          <i class="bi bi-hourglass-split me-1" aria-hidden="true"></i>
          <strong>{{ row.name }}</strong>{{ ' : {{now}} {{until}}, puis {{after}}' | translate: { now: row.now, until: row.until, after: row.after } }}
        </p>
        @if (!locked()) {
          <div class="d-flex flex-wrap gap-2">
            <button type="button" class="btn btn-plain btn-sm" [disabled]="disabled()" (click)="stop(row.order, row.end)">{{ 'Arrêter maintenant' | translate }}</button>
            <div dropdown class="btn-group">
              <button dropdownToggle type="button" class="btn btn-plain btn-sm dropdown-toggle" [attr.aria-label]="text.extend(row.name)">{{ 'Prolonger' | translate }}</button>
              <ul *dropdownMenu class="dropdown-menu">
                @for (minutes of longer; track minutes) {
                  <li><button type="button" class="dropdown-item" (click)="extend(row.end, minutes)">{{ '{{duration}} de plus' | translate: { duration: durationText(minutes) } }}</button></li>
                }
              </ul>
            </div>
          </div>
        }
      </div>
    } @empty {
      @if (!quiet() && !locked() && available().length) {
        <button type="button" class="btn btn-link btn-sm p-0 kb-timed-open" [disabled]="disabled()" (click)="open()">
          <i class="bi bi-hourglass-split me-1" aria-hidden="true"></i>{{ label() | translate }}
        </button>
      }
    }
  `,
})
export class TimedLine {
  /** Les réglages qui se donnent pour une durée. */
  readonly orders = input.required<Order[]>();
  /** Leurs valeurs en vigueur, par code ; absentes si la carte ne les dit pas. */
  readonly current = input.required<Record<string, Values | null>>();
  /** Les fins prévues pour ces réglages. */
  readonly ends = input.required<Schedule[]>();
  /** L'ampoule visée, pour un ordre d'élément. */
  readonly element = input<string | null>(null);
  /** Le nom à montrer devant la valeur : celui de l'ampoule, sinon celui du réglage. */
  readonly name = input<string | null>(null);
  readonly label = input<string>(mark('Pour une durée…'));
  /** Sans bouton : la durée se demande depuis le « … » du réglage. */
  readonly quiet = input(false);
  readonly locked = input(false);
  readonly disabled = input(false);
  /** Envoie un ordre ordinaire : « Arrêter maintenant » remet la valeur d'avant. */
  readonly send = input.required<(order: Order, data: Values) => Promise<boolean>>();
  /** Envoie un ordre pour une durée ; une erreur reste dans la fenêtre. */
  readonly sendFor = input.required<(order: Order, data: Values, minutes: number) => Promise<unknown>>();
  /** Une fin a été prévue, repoussée ou retirée. */
  readonly changed = output();

  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly toasts = inject(Toasts);

  protected readonly durationText = durationText;
  protected readonly text = { extend: (name: string) => t('Prolonger : {{name}}', { name }) };
  protected readonly longer = [15, 30, 60, 120];

  protected readonly rows = computed(() => this.ends().flatMap((end) => {
    const order = this.orders().find((o) => o.code === end.type);
    return order ? [{
      end, order, name: this.name() ?? order.name, now: summary(order, end.undoes ?? {}), after: summary(order, end.data),
      until: untilText(end.nextAt ?? new Date().toISOString()),
    }] : [];
  }));
  /** Ceux dont la carte dit la valeur : les autres, Kiwibi ne saurait pas les remettre. */
  readonly available = computed(() => this.orders().filter((o) => timedStart(o, this.current()[o.code] ?? null)));

  async open(): Promise<void> {
    const element = this.element();
    const { done } = await this.dialogs.open(TimedDialog, {
      heading: this.name() ? t('{{name}} : pour une durée', { name: this.name() }) : t('Pour une durée'),
      orders: this.available(),
      current: Object.fromEntries(this.available().map((o) => [o.code, this.current()[o.code]!])),
      action: (order: Order, data: Values, minutes: number) =>
        this.sendFor()(order, element ? { ...data, [elementKey]: element } : data, minutes),
    });
    if (done) this.changed.emit();
  }

  protected async stop(order: Order, end: Schedule): Promise<void> {
    if (await this.send()(order, end.data)) this.changed.emit();
  }

  protected async extend(end: Schedule, minutes: number): Promise<void> {
    try {
      await firstValueFrom(this.http.post(`/api/schedules/${end.id}/extend`, { minutes }));
    } catch (error) {
      this.toasts.failure(errorMessage(error));
    }
    this.changed.emit();
  }
}
