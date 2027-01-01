import { HttpClient } from '@angular/common/http';
import { Component, OnInit, computed, inject, input, linkedSignal, output, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { withUnit } from '../../core/catalog';
import { errorMessage } from '../../core/errors';
import { MachineCell, MachineGuess, MachineWay, MachineWords, numberText, ruleOf } from '../../core/machines';
import { ValueRule } from '../../core/sensors';
import { t } from '../../core/translation';

/** Une mesure qui n'est pas dans la liste : son nom et son unité s'écrivent. */
const OWN = 'own';

/** Une valeur, d'après son numéro dans la notice ou la case trouvée en explorant : on reconnaît la bonne lecture. */
@Component({
  selector: 'kiwibi-machine-value',
  host: { class: 'd-grid gap-3' },
  imports: [TranslatePipe],
  template: `
    <form class="card mb-0" novalidate (submit)="$event.preventDefault(); read(number())">
      <div class="card-body d-grid gap-3">
        <div class="kb-sense-words align-items-start">
          <div>
            <label class="form-label" for="value-what">{{ 'Que dit-elle ?' | translate }}</label>
            <select id="value-what" class="form-select" (change)="what.set($any($event.target).value)">
              <optgroup [label]="'Une mesure' | translate">
                @for (m of words().measures; track m.code) { <option [value]="m.code" [selected]="what() === m.code">{{ m.name }}</option> }
                <option [value]="own" [selected]="what() === own">{{ 'Une autre mesure…' | translate }}</option>
              </optgroup>
              <optgroup [label]="'Un état' | translate">
                @for (s of words().states; track s.use) { <option [value]="s.use" [selected]="what() === s.use">{{ s.name }}</option> }
              </optgroup>
            </select>
          </div>
          @if (units(); as list) {
            @if (list.length > 1) {
              <div>
                <label class="form-label" for="value-unit">{{ 'Son unité dans la notice' | translate }}</label>
                <select id="value-unit" class="form-select" (change)="unit.set($any($event.target).value)">
                  @for (one of list; track one) { <option [value]="one" [selected]="unit() === one">{{ one }}</option> }
                </select>
              </div>
            }
          } @else if (!state()) {
            <div>
              <label class="form-label" for="value-own">{{ 'Unité' | translate }}</label>
              <input id="value-own" class="form-control" maxlength="12" [value]="unit()" (input)="unit.set($any($event.target).value)" />
            </div>
          }
          <div>
            <label class="form-label" for="value-name">{{ (needsName() ? 'Son nom' : "Précision (s'il y en a deux)") | translate }}</label>
            <input id="value-name" class="form-control" maxlength="60" [value]="name()" (input)="name.set($any($event.target).value)" />
          </div>
          @if (cell(); as one) {
            <div><span class="form-label d-block">{{ 'Sa case' | translate }}</span><strong class="d-block py-2">{{ one.address }}</strong></div>
          } @else {
            <div>
              <label class="form-label" for="value-number">{{ 'Son numéro dans la notice' | translate }}</label>
              <input id="value-number" class="form-control" maxlength="8" autocomplete="off" aria-describedby="value-help" [value]="number()" (input)="number.set($any($event.target).value)" />
              <div id="value-help" class="form-text">{{ '« Registre », « adresse » ou « register » : 1, 30001, 0x0001…' | translate }}</div>
            </div>
          }
        </div>
        <div>
          <button type="submit" class="btn" [class]="guesses() ? 'btn-plain' : 'btn-primary'" [disabled]="busy() || (!cell() && !number().trim())">
            <i class="bi bi-arrow-repeat me-2" aria-hidden="true"></i>{{ guesses() ? ('Relire' | translate) : ('Lire maintenant' | translate) }}
          </button>
        </div>
        @if (problem(); as text) { <div class="kb-alert mb-0" role="alert"><i class="bi bi-exclamation-triangle" aria-hidden="true"></i>{{ text }}</div> }
      </div>
    </form>
    @if (guesses(); as list) {
      <section class="card mb-0" [attr.aria-label]="'Ce que la machine répond' | translate" aria-live="polite">
        <div class="card-body d-grid gap-3">
          @if (list.length) {
            <div>
              <h2 class="h3 mb-1">{{ state() ? ('Que dit la machine en ce moment ?' | translate) : ('Laquelle ressemble à la réalité ?' | translate) }}</h2>
              <p class="small text-secondary mb-0">{{ state() ? ('Lu à l’instant. Choisissez ce qui est vrai maintenant.' | translate) : ('Lu à l’instant sur la machine. Regardez son écran, ou un autre instrument.' | translate) }}</p>
            </div>
            <div class="kb-segments" role="group" [attr.aria-label]="'Les lectures possibles' | translate">
              @for (one of readings(); track one.key) {
                <button type="button" class="btn btn-plain kb-reading" [class.active]="picked() === one.key" [attr.aria-pressed]="picked() === one.key" (click)="picked.set(one.key)">
                  <strong class="d-block fs-4">{{ one.text }}</strong><span class="d-block small">{{ one.detail }}</span>
                </button>
              }
            </div>
          } @else { <p class="mb-0">{{ 'La machine répond, mais refuse ce numéro.' | translate }}</p> }
          @if (!cell() && near().length) {
            <details [open]="!list.length">
              <summary>{{ 'Aucune ne convient' | translate }}</summary>
              <p class="mt-2">{{ "Vérifiez le numéro, ou essayez celui juste avant et celui juste après : certaines notices comptent à partir de 0, d'autres de 1." | translate }}</p>
              <div class="d-flex flex-wrap gap-2">
                @for (one of near(); track one) { <button type="button" class="btn btn-plain" (click)="number.set(one); read(one)">{{ 'Essayer la case {{number}}' | translate: { number: one } }}</button> }
              </div>
            </details>
          }
          @if (list.length) {
            <div><button type="button" class="btn btn-primary" [disabled]="picked() === null || (needsName() && !name().trim())" (click)="keep()">{{ "C'est celle-là" | translate }}</button></div>
          }
        </div>
      </section>
    }
  `,
})
export class MachineValue implements OnInit {
  readonly way = input.required<MachineWay>();
  readonly words = input.required<MachineWords>();
  /** Trouvée en explorant. Null : on a la notice. */
  readonly cell = input<MachineCell | null>(null);
  readonly added = output<ValueRule>();
  readonly silent = output<void>();

  private readonly http = inject(HttpClient);
  protected readonly own = OWN;
  protected readonly what = linkedSignal(() => this.cell()?.measure ?? 'temperature');
  protected readonly state = computed(() => this.words().states.some((s) => s.use === this.what()));
  /** Null : elle s'écrit, ou n'a pas de sens. */
  protected readonly units = computed(() => this.words().measures.find((m) => m.code === this.what())?.units ?? null);
  protected readonly unit = linkedSignal(() => this.units()?.[0] ?? '');
  protected readonly needsName = computed(() => this.what() === OWN);
  protected readonly name = signal('');
  protected readonly number = signal('');
  protected readonly busy = signal(false);
  protected readonly problem = signal<string | null>(null);
  /** Une autre question rend les réponses d'avant sans objet. */
  protected readonly guesses = linkedSignal<unknown, MachineGuess[] | null>({
    source: () => [this.what(), this.unit(), this.number()], computation: () => null,
  });
  protected readonly picked = linkedSignal<unknown, string | null>({ source: this.guesses, computation: () => null });

  protected readonly readings = computed(() => (this.guesses() ?? []).flatMap((guess) => {
    if (this.state()) {
      const place = t('case {{number}} : {{value}}', { number: guess.address, value: guess.value });
      return this.stateWords().map((text, i) => ({ key: `${guess.spot} ${i}`, guess, text, detail: place, on: i === 0 }));
    }
    return [{ key: `${guess.spot} ${guess.factor}`, guess, text: withUnit(numberText(guess.value, 3), this.unit()), detail: this.detail(guess), on: true }];
  }));

  ngOnInit(): void {
    if (this.cell()) void this.read('');
  }

  /** Les numéros voisins, écrits comme le sien. */
  protected readonly near = computed(() => {
    const text = this.number().trim();
    const hex = /^0x/i.test(text);
    const value = hex ? parseInt(text.slice(2), 16) : Number(text);
    if (!text || !Number.isInteger(value)) return [];
    return [value - 1, value + 1].filter((n) => n >= 0).map((n) => (hex ? `0x${n.toString(16).toUpperCase().padStart(4, '0')}` : String(n)));
  });

  protected async read(number: string): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.problem.set(null);
    const cell = this.cell();
    const known = this.units() !== null;
    try {
      const answer = await firstValueFrom(this.http.post<{ silent: boolean; guesses: MachineGuess[] }>('/api/machines/guess', {
        way: this.way(), number: cell ? String(cell.address) : number, area: cell?.area ?? null,
        measure: known ? this.what() : null, unit: known ? this.unit() : null, state: this.state(),
      }));
      if (answer.silent) this.silent.emit();
      else this.guesses.set(answer.guesses);
    } catch (error) {
      this.problem.set(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }

  protected keep(): void {
    const reading = this.readings().find((r) => r.key === this.picked())!;
    const { guess } = reading;
    const name = this.name().trim() || null;
    if (this.state()) {
      // Ce qu'elle écrit maintenant veut dire ce que l'on a choisi ; son contraire est tout le reste.
      const now = String(guess.value);
      const other = guess.value === 0 ? '1' : '0';
      const [on, off] = reading.on ? [now, other] : [other, now];
      return this.added.emit(ruleOf(guess.spot, { use: this.what() as ValueRule['use'], name, on, off }));
    }
    const decimals = Math.min(3, /\.(\d+)/.exec(String(guess.value))?.[1].length ?? (guess.factor < 1 ? Math.round(-Math.log10(guess.factor)) : 0));
    this.added.emit(ruleOf(guess.spot, { measure: this.what() === OWN ? null : this.what(), name, unit: this.unit().trim() || null, decimals, factor: guess.factor }));
  }

  /** D'abord ce que veut dire « oui ». */
  private stateWords(): string[] {
    switch (this.what()) {
      case 'opening': return [t('Ouverte'), t('Fermée')];
      case 'presence': return [t("Quelqu'un"), t('Personne')];
      case 'running': return [t('En marche'), t("À l'arrêt")];
      default: return [t('Alerte'), t('Rien à signaler')];
    }
  }

  private detail(guess: MachineGuess): string {
    const large = /32|64/.test(guess.spot);
    const how = large ? t('grand nombre, sur deux cases') : guess.factor === 1 ? t('tel quel') : guess.factor > 1 ? t('multiplié par {{count}}', { count: guess.factor })
      : t('divisé par {{count}}', { count: Math.round(1 / guess.factor) });
    return guess.likely ? `${how} · ${t('vraisemblable')}` : how;
  }
}
