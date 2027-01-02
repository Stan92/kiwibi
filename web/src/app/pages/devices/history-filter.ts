import { Component, computed, inject, input, model } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TranslatePipe } from '@ngx-translate/core';
import { defineLocale, frLocale } from 'ngx-bootstrap/chronos';
import { calendarLanguage, typedDate } from '../../shared/date-field';
import { BsDaterangepickerConfig, BsDaterangepickerDirective, BsDaterangepickerInputDirective } from 'ngx-bootstrap/datepicker';

/** Ce qu'on veut voir d'un historique. Les jours s'écrivent « 2026-12-18 » ; vide : pas de limite. */
export interface HistoryChoice {
  kind: string;
  from: string;
  to: string;
  /** Là où l'on choisit aussi un lieu ou un appareil. */
  place?: string;
  device?: string;
}

export const everything: HistoryChoice = { kind: '', from: '', to: '' };

defineLocale('fr', frLocale);

/** « 2026-12-18 », à l'heure de ce navigateur. */
const dayOf = (date: Date | undefined): string =>
  date && !Number.isNaN(date.getTime())
    ? `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`
    : '';

/** Les filtres d'un historique : une sorte, et une période ; d'autres champs peuvent s'y ajouter, en tête. */
@Component({
  selector: 'kiwibi-history-filter',
  imports: [BsDaterangepickerDirective, BsDaterangepickerInputDirective, FormsModule, TranslatePipe],
  template: `
    <div class="kb-history-filter" role="group" [attr.aria-label]="'Filtres' | translate">
      <ng-content />
      <div>
        <label class="form-label small" [for]="prefix() + '-kind'">{{ label() }}</label>
        <select class="form-select" [id]="prefix() + '-kind'" (change)="choose($any($event.target).value)">
          <option value="" [selected]="!choice().kind">{{ all() }}</option>
          @for (kind of kinds(); track kind.code) {
            <option [value]="kind.code" [selected]="kind.code === choice().kind">{{ kind.name }}</option>
          }
        </select>
      </div>
      <div>
        <label class="form-label small" [for]="prefix() + '-period'">{{ 'Période' | translate }}</label>
        <input
          type="text" class="form-control" [id]="prefix() + '-period'" [placeholder]="'Toutes les dates' | translate" autocomplete="off"
          bsDaterangepicker [bsConfig]="calendar()" [ngModel]="range()" (ngModelChange)="pick($event)"
        />
      </div>
      <button type="button" class="btn btn-plain" [disabled]="!active()" (click)="choice.set(everything)">{{ 'Tout montrer' | translate }}</button>
    </div>
  `,
})
export class HistoryFilter {
  /** Commence les identifiants des champs : deux filtres vivent dans la même page. */
  readonly prefix = input.required<string>();
  /** « Type d'événement » */
  readonly label = input.required<string>();
  /** « Tous les événements » */
  readonly all = input.required<string>();
  readonly kinds = input.required<{ code: string; name: string }[]>();
  readonly choice = model.required<HistoryChoice>();

  protected readonly everything = everything;
  protected readonly active = computed(() => Object.values(this.choice()).some(Boolean));
  /** Les deux jours choisis, pour le calendrier. */
  protected readonly range = computed(() => {
    const { from, to } = this.choice();
    return from && to ? [new Date(`${from}T00:00`), new Date(`${to}T00:00`)] : undefined;
  });
  /** Un seul mois : le second serait le mois prochain, où rien n'est encore arrivé. */
  protected readonly calendar = computed<Partial<BsDaterangepickerConfig>>(() => ({
    containerClass: 'theme-kiwibi', rangeInputFormat: typedDate(), showWeekNumbers: false, adaptivePosition: true,
    isAnimated: false, maxDate: new Date(), displayMonths: 1,
  }));

  constructor() {
    calendarLanguage();
  }

  protected choose(kind: string): void {
    this.choice.update((choice) => ({ ...choice, kind }));
  }

  /** Choisie dans le calendrier, ou tapée. Il annonce aussi la valeur qu'on vient de lui donner : seul un changement compte. */
  protected pick(range: (Date | undefined)[] | null | undefined): void {
    const [from, to] = [dayOf(range?.[0]), dayOf(range?.[1])];
    const now = this.choice();
    if (from !== now.from || to !== now.to) this.choice.set({ ...now, from, to });
  }
}
