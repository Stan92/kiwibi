import { HttpClient, httpResource } from '@angular/common/http';
import { NgTemplateOutlet } from '@angular/common';
import { Component, DestroyRef, OnInit, computed, effect, inject, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { withUnit } from '../../core/catalog';
import { errorMessage } from '../../core/errors';
import { dateTime } from '../../core/format';
import { latest } from '../../core/latest';
import { locale } from '../../core/locale';
import { SensorMessage, SensorPreview, SensorValue, SensorValues, StateUse, ValueRule } from '../../core/sensors';
import { t } from '../../core/translation';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';

/** Une valeur à l'écran : ce qu'on en a dit, et ce qu'on pourrait corriger. */
interface Row {
  key: string;
  value: SensorValue;
  rule: ValueRule;
  /** Proposée à ignorer : repliée sous les autres, même si l'on change d'avis ensuite. */
  aside: boolean;
}

/** Une mesure qui n'est pas dans la liste : son nom et son unité s'écrivent. */
const OWN = 'own';
const IGNORE = 'ignore';
const MOMENT = 'moment';

/** Ce que veulent dire les valeurs d'un capteur du commerce : une liste à relire, déjà remplie quand Kiwibi a deviné. */
@Component({
  imports: [DialogFrame, NgTemplateOutlet, TranslatePipe],
  template: `
    <kiwibi-dialog
      [heading]="heading()" [label]="ready() ? (values()?.qualified ? ('Enregistrer' | translate) : ('C\\'est bon' | translate)) : ('Fermer' | translate)"
      [closeOnly]="!ready()" [busy]="busy()" [error]="error() ?? failure()" (save)="ready() ? save() : close()" (cancel)="close()"
    >
      @if (values(); as v) {
        @if (v.binary) {
          <p class="mb-0">{{ 'Ce capteur envoie des données brutes, sans nom ni texte. Kiwibi ne sait pas encore les lire ; ses messages sont gardés 7 jours.' | translate }}</p>
        } @else if (!rows().length) {
          <p class="mb-0">{{ "Ses messages ne contiennent aucune valeur à lire. S'il en envoie une autre sorte, revenez ici après." | translate }}</p>
        } @else {
          <p>
            @if (v.like) { {{ 'Le même modèle que « {{name}} » : voici ses réglages. Vérifiez, puis enregistrez.' | translate: { name: v.like } }} }
            @else if (v.qualified) { {{ 'Ses messages encore gardés seront relus avec vos changements.' | translate }} }
            @else { {{ "Dites ce que veut dire chaque valeur. Kiwibi a rempli ce qu'il a reconnu." | translate }} }
          </p>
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

          <section class="kb-well mt-3" aria-live="polite" [attr.aria-label]="'Ce que cela donnerait' | translate">
            <h3 class="h5 mb-2">{{ 'Sur ses derniers messages, cela donnerait' | translate }}</h3>
            @if (preview()?.problem; as problem) { <p class="mb-0 text-danger">{{ problem }}</p> }
            @else if (lines().length) {
              <ul class="list-unstyled mb-0 d-grid gap-1">
                @for (line of lines(); track $index) { <li><span class="text-secondary small me-2">{{ line.when }}</span><strong>{{ line.text }}</strong></li> }
              </ul>
            } @else if (preview()) { <p class="mb-0 text-secondary">{{ 'Rien à lire dans ses derniers messages.' | translate }}</p> }
            @else { <p class="mb-0 text-secondary">{{ 'Chargement…' | translate }}</p> }
          </section>

          <div class="mt-3">
            <label class="form-label" for="sensor-model">{{ 'Nom de ce modèle (facultatif)' | translate }}</label>
            <input id="sensor-model" class="form-control" maxlength="60" [value]="model()" (input)="model.set($any($event.target).value)" />
            <p class="form-text mb-0">{{ 'Au prochain capteur identique, ces réglages seront proposés tout de suite.' | translate }}</p>
          </div>
          <details class="mt-3" (toggle)="raw.set($any($event.target).open)">
            <summary>{{ 'Ses derniers messages, tels quels' | translate }}</summary>
            @for (message of messages(); track message.id) {
              <div class="small mt-2"><strong class="kb-code text-break">{{ message.topic || ('Sans adresse' | translate) }}</strong></div>
              <pre class="kb-code small bg-body-tertiary p-2 mb-0 overflow-auto" tabindex="0">{{ message.text }}</pre>
            }
          </details>
        }
      } @else if (!failure()) {
        <p class="text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
      }
    </kiwibi-dialog>

    <ng-template #one let-row>
      <fieldset class="kb-sense">
        <legend class="kb-sense-path">
          <span class="kb-code text-break">{{ nameOf(row) }}</span>
          @if (row.value.new) { <span class="badge kb-badge">{{ 'Nouvelle' | translate }}</span> }
          @if (row.value.missing) { <span class="badge kb-badge">{{ 'Plus reçue récemment' | translate }}</span> }
        </legend>
        @if (row.value.seen.length) { <div class="kb-sense-seen kb-code">{{ row.value.seen.slice(0, 3).join(' · ') }}</div> }
        @if (row.value.why) { <div class="small text-secondary">{{ row.value.why }}</div> }
        @else if (row.value.trust === 'likely' && row.rule.use !== 'ignore') {
          <div class="small kb-sense-doubt"><i class="bi bi-question-circle me-1" aria-hidden="true"></i>{{ 'À vérifier : Kiwibi hésite' | translate }}</div>
        }
        <div class="kb-sense-choice">
          <select class="form-select" [attr.aria-label]="label.what(nameOf(row))" (change)="choose(row, $any($event.target).value)">
            <option [value]="ignore" [selected]="choiceOf(row) === ignore">{{ 'Ignorer' | translate }}</option>
            <optgroup [label]="'Une mesure' | translate">
              @for (m of values()!.measures; track m.code) { <option [value]="'m:' + m.code" [selected]="choiceOf(row) === 'm:' + m.code">{{ m.name }}</option> }
              <option [value]="own" [selected]="choiceOf(row) === own">{{ 'Une autre mesure…' | translate }}</option>
            </optgroup>
            <optgroup [label]="'Un état' | translate">
              @for (s of values()!.states; track s.use) { <option [value]="s.use" [selected]="choiceOf(row) === s.use">{{ s.name }}</option> }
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
export class QualifyDialog extends DialogBase implements OnInit {
  sensor = { id: '', name: '' };

  private readonly http = inject(HttpClient);
  protected readonly ignore = IGNORE;
  protected readonly own = OWN;
  protected readonly moment = MOMENT;
  protected readonly values = signal<SensorValues | null>(null);
  protected readonly rows = signal<Row[]>([]);
  protected readonly model = signal('');
  protected readonly failure = signal<string | null>(null);
  protected readonly main = computed(() => this.rows().filter((r) => !r.aside));
  protected readonly aside = computed(() => this.rows().filter((r) => r.aside));
  protected readonly ready = computed(() => this.rows().length > 0 && !this.values()!.binary);
  protected readonly heading = computed(() =>
    this.values()?.qualified ? t('Les valeurs de {{name}}', { name: this.sensor.name }) : t('Qualifier {{name}}', { name: this.sensor.name }));
  protected readonly label = {
    what: (name: string) => t('Ce que veut dire {{name}}', { name }),
    unit: (name: string) => t('Unité de {{name}}', { name }),
    named: (name: string) => t('Nom pour {{name}}', { name }),
  };

  /** Ce qui part au serveur. Une saisie ne demande un aperçu qu'après un court arrêt. */
  private readonly body = computed(() => ({ model: this.model(), values: this.rows().map((r) => r.rule) }));
  private readonly settled = signal<{ values: ValueRule[] } | null>(null);
  private readonly previewing = httpResource<SensorPreview>(() =>
    this.settled() ? { url: `/api/sensors/${this.sensor.id}/preview`, method: 'POST', body: this.settled() } : undefined);
  protected readonly preview = latest(this.previewing);
  protected readonly lines = computed(() => (this.preview()?.lines ?? []).map((line) => ({
    when: dateTime(line.at),
    text: line.items.map((i) => (i.value === null ? `${i.name} : ${i.state}`
      : `${i.name} ${withUnit(i.value.toLocaleString(locale(), { maximumFractionDigits: i.decimals }), i.unit)}`)).join(' · '),
  })));

  protected readonly raw = signal(false);
  private readonly rawList = httpResource<{ items: SensorMessage[] }>(() => (this.raw() ? `/api/sensors/${this.sensor.id}/messages` : undefined));
  protected readonly messages = computed(() => (this.rawList.hasValue() ? this.rawList.value().items.slice(0, 5) : []));

  constructor() {
    super();
    let wait: ReturnType<typeof setTimeout> | undefined;
    effect(() => {
      const body = this.body();
      clearTimeout(wait);
      if (body.values.length) wait = setTimeout(() => this.settled.set(body), 300);
    });
    inject(DestroyRef).onDestroy(() => clearTimeout(wait));
  }

  async ngOnInit(): Promise<void> {
    try {
      const values = await firstValueFrom(this.http.get<SensorValues>(`/api/sensors/${this.sensor.id}/values`));
      this.values.set(values);
      this.model.set(values.model ?? '');
      this.rows.set(values.values.map((value) => ({
        key: `${value.rule.topic} ${value.rule.path}`, value, rule: value.rule, aside: value.rule.use === 'ignore',
      })));
    } catch (error) {
      this.failure.set(errorMessage(error));
    }
  }

  /** « battery.percent » ; pour une valeur seule, son adresse. Avec l'adresse si le même nom arrive par deux chemins. */
  protected nameOf(row: Row): string {
    const { topic, path } = row.rule;
    if (!path) return topic || t('La valeur');
    return this.rows().some((r) => r !== row && r.rule.path === path && r.rule.topic !== topic) ? `${topic} › ${path}` : path;
  }

  protected choiceOf(row: Row): string {
    const { use, measure } = row.rule;
    return use === 'measure' ? (measure ? `m:${measure}` : OWN) : use;
  }

  protected unitsOf(row: Row): string[] | null {
    return this.values()!.measures.find((m) => m.code === row.rule.measure)?.units ?? null;
  }

  /** Ce qu'il faut demander pour un état : ses deux mots, aucun s'il est montré tel quel. Null : ce n'est pas un état. */
  protected wordsOf(row: Row): string[] | null {
    switch (row.rule.use) {
      case 'opening': return [t('« Ouverte » quand il écrit'), t('« Fermée » quand il écrit')];
      case 'presence': return [t("« Quelqu'un » quand il écrit"), t('« Personne » quand il écrit')];
      case 'running': return [t('« En marche » quand il écrit'), t("« À l'arrêt » quand il écrit")];
      case 'alarm': return [t('« Alerte » quand il écrit'), t('« Rien à signaler » quand il écrit')];
      case 'text': return [];
      default: return null;
    }
  }

  protected choose(row: Row, choice: string): void {
    const { topic, path } = row.rule;
    const bare: ValueRule = { topic, path, use: 'ignore', measure: null, name: null, unit: null, decimals: 1, factor: 1, add: 0, skip: null, on: null, off: null, code: null };
    if (choice === IGNORE) return this.set(row, bare);
    if (choice === MOMENT) return this.set(row, { ...bare, use: MOMENT });
    if (choice === OWN) return this.set(row, { ...bare, use: 'measure', decimals: decimalsOf(row.value.seen) });
    if (choice.startsWith('m:')) {
      const measure = choice.slice(2);
      return this.set(row, { ...bare, use: 'measure', measure, unit: this.values()!.measures.find((m) => m.code === measure)!.units[0] });
    }
    // Les deux mots déjà vus : il ne reste souvent qu'à les remettre dans le bon ordre.
    const { on, off } = row.value.rule;
    const [first, second] = row.value.seen;
    this.set(row, { ...bare, use: choice as StateUse, on: choice === 'text' ? null : on ?? first ?? null, off: choice === 'text' ? null : on ? off : second ?? null });
  }

  protected set(row: Row, change: Partial<ValueRule>): void {
    this.rows.update((rows) => rows.map((r) => (r.key === row.key ? { ...r, rule: { ...r.rule, ...change } } : r)));
  }

  /** Null : rien d'écrit, ou pas un nombre. */
  protected number(event: Event): number | null {
    const value = (event.target as HTMLInputElement).valueAsNumber;
    return Number.isFinite(value) ? value : null;
  }

  protected save(): Promise<void> {
    return this.run(() => firstValueFrom(this.http.put(`/api/sensors/${this.sensor.id}/rule`, this.body())));
  }
}

/** Autant de décimales qu'il en écrit, 3 au plus. */
export const decimalsOf = (seen: string[]): number => Math.min(3, Math.max(0, ...seen.map((s) => /[.,](\d+)/.exec(s)?.[1].length ?? 0)));
