import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, input, model } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { SensorValues, StateUse, ValueRule } from '../../core/sensors';
import { t } from '../../core/translation';

/** Une valeur, et ce que Kiwibi en propose. */
export interface SenseValue {
  rule: ValueRule;
  trust: 'none' | 'likely' | 'sure';
  why: string | null;
  /** Ce qu'elle a valu, la plus récente d'abord ; ou, pour plusieurs capteurs, ce qu'elle vaut chez quelques-uns. */
  seen?: string[];
  samples?: { sensor: string; text: string }[];
  new?: boolean;
  missing?: boolean;
}

/** Une valeur à l'écran : ce qu'on en a dit, et ce qu'on pourrait corriger. */
export interface SenseRow {
  key: string;
  value: SenseValue;
  rule: ValueRule;
  /** Proposée à ignorer : repliée sous les autres, même si l'on change d'avis ensuite. */
  aside: boolean;
}

export const senseRows = (values: SenseValue[]): SenseRow[] => values.map((value) => ({
  key: `${value.rule.topic} ${value.rule.path}`, value, rule: value.rule, aside: value.rule.use === 'ignore',
}));

/** Une mesure qui n'est pas dans la liste : son nom et son unité s'écrivent. */
const OWN = 'own';
const IGNORE = 'ignore';
const MOMENT = 'moment';

/** Une ligne par valeur, déjà remplie quand Kiwibi a deviné : pour un capteur, ou pour plusieurs à la fois. */
@Component({
  selector: 'kiwibi-senses',
  imports: [NgTemplateOutlet, TranslatePipe],
  template: `
    <div class="kb-sense-list">
      @for (row of main(); track row.key) { <ng-container [ngTemplateOutlet]="one" [ngTemplateOutletContext]="{ $implicit: row }" /> }
    </div>
    @if (aside().length) {
      <details class="mt-3" [open]="!main().length">
        <summary>{{ 'Valeurs laissées de côté ({{count}})' | translate: { count: aside().length } }}</summary>
        <div class="kb-sense-list mt-2">
          @for (row of aside(); track row.key) { <ng-container [ngTemplateOutlet]="one" [ngTemplateOutletContext]="{ $implicit: row }" /> }
        </div>
      </details>
    }

    <ng-template #one let-row>
      <fieldset class="kb-sense">
        <legend class="kb-sense-path">
          <span class="kb-code text-break">{{ nameOf(row) }}</span>
          @if (row.value.new) { <span class="badge kb-badge">{{ 'Nouvelle' | translate }}</span> }
          @if (row.value.missing) { <span class="badge kb-badge">{{ 'Plus reçue récemment' | translate }}</span> }
        </legend>
        @if (row.value.samples; as samples) {
          <ul class="kb-sense-samples">
            @for (sample of samples; track $index) { <li><strong class="kb-code">{{ sample.text }}</strong><span class="small text-secondary">{{ sample.sensor }}</span></li> }
          </ul>
        } @else if (row.value.seen?.length) { <div class="kb-sense-seen kb-code">{{ row.value.seen.slice(0, 3).join(' · ') }}</div> }
        @if (row.value.why) { <div class="small text-secondary">{{ row.value.why }}</div> }
        @else if (row.value.trust === 'likely' && row.rule.use !== 'ignore') {
          <div class="small kb-sense-doubt"><i class="bi bi-question-circle me-1" aria-hidden="true"></i>{{ 'À vérifier : Kiwibi hésite' | translate }}</div>
        }
        <div class="kb-sense-choice">
          <select class="form-select" [attr.aria-label]="label.what(nameOf(row))" (change)="choose(row, $any($event.target).value)">
            <option [value]="ignore" [selected]="choiceOf(row) === ignore">{{ 'Ignorer' | translate }}</option>
            <optgroup [label]="'Une mesure' | translate">
              @for (m of measures(); track m.code) { <option [value]="'m:' + m.code" [selected]="choiceOf(row) === 'm:' + m.code">{{ m.name }}</option> }
              <option [value]="own" [selected]="choiceOf(row) === own">{{ 'Une autre mesure…' | translate }}</option>
            </optgroup>
            <optgroup [label]="'Un état' | translate">
              @for (s of states(); track s.use) { <option [value]="s.use" [selected]="choiceOf(row) === s.use">{{ s.name }}</option> }
            </optgroup>
            <option [value]="moment" [selected]="choiceOf(row) === moment">{{ "L'heure de la mesure" | translate }}</option>
          </select>
          @if (unitsOf(row); as units) {
            @if (units.length > 1) {
              <select class="form-select kb-sense-unit" [attr.aria-label]="label.unit(nameOf(row))" (change)="set(row, { unit: $any($event.target).value })">
                @for (unit of units; track unit) { <option [value]="unit" [selected]="row.rule.unit === unit">{{ unit }}</option> }
              </select>
            } @else { <span class="align-self-center">{{ units[0] }}</span> }
          }
        </div>
        @if (choiceOf(row) === own) {
          <div class="kb-sense-choice">
            <input class="form-control" maxlength="60" [placeholder]="'Son nom' | translate" [attr.aria-label]="label.named(nameOf(row))" [value]="row.rule.name ?? ''" (input)="set(row, { name: $any($event.target).value })" />
            <input class="form-control kb-sense-unit" maxlength="12" [placeholder]="'Unité' | translate" [attr.aria-label]="label.unit(nameOf(row))" [value]="row.rule.unit ?? ''" (input)="set(row, { unit: $any($event.target).value })" />
          </div>
        }
        @if (wordsOf(row); as words) {
          <input class="form-control mb-2" maxlength="60" [placeholder]="'Son nom : Porte du frigo…' | translate" [attr.aria-label]="label.named(nameOf(row))" [value]="row.rule.name ?? ''" (input)="set(row, { name: $any($event.target).value })" />
          @if (words.length) {
            <div class="kb-sense-words">
              <label><span class="small">{{ words[0] }}</span><input class="form-control kb-code" maxlength="60" [value]="row.rule.on ?? ''" (input)="set(row, { on: $any($event.target).value })" /></label>
              <label><span class="small">{{ words[1] }}</span><input class="form-control kb-code" maxlength="60" [value]="row.rule.off ?? ''" (input)="set(row, { off: $any($event.target).value })" /></label>
            </div>
          }
        }
        @if (row.rule.use === 'measure') {
          <details class="small" [open]="row.value.rule.factor !== 1 || row.value.rule.add !== 0 || row.value.rule.skip !== null">
            <summary>{{ 'Corriger' | translate }}</summary>
            <div class="kb-sense-words mt-2">
              <label><span>{{ 'Multiplier par' | translate }}</span><input class="form-control" type="number" step="any" [value]="row.rule.factor" (input)="set(row, { factor: number($event) ?? 0 })" /></label>
              <label><span>{{ 'Ajouter' | translate }}</span><input class="form-control" type="number" step="any" [value]="row.rule.add" (input)="set(row, { add: number($event) ?? 0 })" /></label>
              <label><span>{{ 'Ne rien lire si elle vaut' | translate }}</span><input class="form-control" type="number" step="any" [value]="row.rule.skip ?? ''" (input)="set(row, { skip: number($event) })" /></label>
              @if (choiceOf(row) !== own) {
                <label><span>{{ 'Précision (s\\'il y en a deux)' | translate }}</span><input class="form-control" maxlength="60" [value]="row.rule.name ?? ''" (input)="set(row, { name: $any($event.target).value })" /></label>
              }
            </div>
          </details>
        }
      </fieldset>
    </ng-template>
  `,
})
export class SenseList {
  readonly rows = model.required<SenseRow[]>();
  readonly measures = input.required<SensorValues['measures']>();
  readonly states = input.required<SensorValues['states']>();

  protected readonly ignore = IGNORE;
  protected readonly own = OWN;
  protected readonly moment = MOMENT;
  protected readonly main = computed(() => this.rows().filter((r) => !r.aside));
  protected readonly aside = computed(() => this.rows().filter((r) => r.aside));
  protected readonly label = {
    what: (name: string) => t('Ce que veut dire {{name}}', { name }),
    unit: (name: string) => t('Unité de {{name}}', { name }),
    named: (name: string) => t('Nom pour {{name}}', { name }),
  };

  /** « battery.percent » ; pour une valeur seule, son adresse. Avec l'adresse si le même nom arrive par deux chemins. */
  protected nameOf(row: SenseRow): string {
    const { topic, path } = row.rule;
    if (!path) return topic || t('La valeur');
    return this.rows().some((r) => r !== row && r.rule.path === path && r.rule.topic !== topic) ? `${topic} › ${path}` : path;
  }

  protected choiceOf(row: SenseRow): string {
    const { use, measure } = row.rule;
    return use === 'measure' ? (measure ? `m:${measure}` : OWN) : use;
  }

  protected unitsOf(row: SenseRow): string[] | null {
    return this.measures().find((m) => m.code === row.rule.measure)?.units ?? null;
  }

  /** Ce qu'il faut demander pour un état : ses deux mots, aucun s'il est montré tel quel. Null : ce n'est pas un état. */
  protected wordsOf(row: SenseRow): string[] | null {
    switch (row.rule.use) {
      case 'opening': return [t('« Ouverte » quand il écrit'), t('« Fermée » quand il écrit')];
      case 'presence': return [t("« Quelqu'un » quand il écrit"), t('« Personne » quand il écrit')];
      case 'running': return [t('« En marche » quand il écrit'), t("« À l'arrêt » quand il écrit")];
      case 'alarm': return [t('« Alerte » quand il écrit'), t('« Rien à signaler » quand il écrit')];
      case 'text': return [];
      default: return null;
    }
  }

  protected choose(row: SenseRow, choice: string): void {
    const { topic, path } = row.rule;
    const bare: ValueRule = { topic, path, use: 'ignore', measure: null, name: null, unit: null, decimals: 1, factor: 1, add: 0, skip: null, on: null, off: null, code: null };
    if (choice === IGNORE) return this.set(row, bare);
    if (choice === MOMENT) return this.set(row, { ...bare, use: MOMENT });
    if (choice === OWN) return this.set(row, { ...bare, use: 'measure', decimals: decimalsOf(row.value.seen ?? []) });
    if (choice.startsWith('m:')) {
      const measure = choice.slice(2);
      return this.set(row, { ...bare, use: 'measure', measure, unit: this.measures().find((m) => m.code === measure)!.units[0] });
    }
    // Les deux mots déjà vus : il ne reste souvent qu'à les remettre dans le bon ordre.
    const { on, off } = row.value.rule;
    const [first, second] = row.value.seen ?? [];
    this.set(row, { ...bare, use: choice as StateUse, on: choice === 'text' ? null : on ?? first ?? null, off: choice === 'text' ? null : on ? off : second ?? null });
  }

  protected set(row: SenseRow, change: Partial<ValueRule>): void {
    this.rows.update((rows) => rows.map((r) => (r.key === row.key ? { ...r, rule: { ...r.rule, ...change } } : r)));
  }

  /** Null : rien d'écrit, ou pas un nombre. */
  protected number(event: Event): number | null {
    const value = (event.target as HTMLInputElement).valueAsNumber;
    return Number.isFinite(value) ? value : null;
  }
}

/** Autant de décimales qu'il en écrit, 3 au plus. */
export const decimalsOf = (seen: string[]): number => Math.min(3, Math.max(0, ...seen.map((s) => /[.,](\d+)/.exec(s)?.[1].length ?? 0)));
