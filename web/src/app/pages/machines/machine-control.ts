import { HttpClient } from '@angular/common/http';
import { Component, OnInit, computed, inject, input, linkedSignal, output, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { withUnit } from '../../core/catalog';
import { errorMessage } from '../../core/errors';
import { ControlKind, MachineControl, MachineGuess, MachineWay, TrialItem, isCoil, numberText, ruleOf, trialText } from '../../core/machines';
import { mark, t } from '../../core/translation';

const kinds: { code: ControlKind; icon: string; name: string }[] = [
  { code: 'switch', icon: 'bi-toggle-on', name: mark('Marche ou arrêt') },
  { code: 'number', icon: 'bi-sliders', name: mark('Un nombre') },
  { code: 'button', icon: 'bi-hand-index', name: mark('Un appui') },
];

/** Décrit une commande : ce qu'elle règle, où elle s'écrit, et ce qu'elle n'a pas le droit de dépasser. */
@Component({
  selector: 'kiwibi-machine-control',
  host: { class: 'd-grid gap-3' },
  imports: [TranslatePipe],
  template: `
    <section class="card mb-0">
      <form class="card-body d-grid gap-3" novalidate (submit)="$event.preventDefault(); read()">
        <h2 class="h3 mb-0">{{ 'Que voulez-vous régler ?' | translate }}</h2>
        @if (!fixed()) {
          <div class="kb-segments" role="group" [attr.aria-label]="'Sorte de commande' | translate">
            @for (one of kinds; track one.code) {
              <button type="button" class="btn btn-plain" [class.active]="kind() === one.code" [attr.aria-pressed]="kind() === one.code" (click)="kind.set(one.code)">
                <i class="bi me-2" [class]="one.icon" aria-hidden="true"></i>{{ one.name | translate }}
              </button>
            }
          </div>
        }
        <div class="kb-sense-words align-items-start">
          <div>
            <label class="form-label" for="control-name">{{ 'Son nom' | translate }}</label>
            <input id="control-name" class="form-control" maxlength="60" [placeholder]="kind() === 'number' ? ('Température voulue' | translate) : ('Pompe' | translate)" [value]="name()" (input)="name.set($any($event.target).value)" />
          </div>
          @if (kind() === 'number') {
            <div>
              <label class="form-label" for="control-unit">{{ 'Unité' | translate }}</label>
              <input id="control-unit" class="form-control" maxlength="12" placeholder="°C" [value]="unit()" (input)="unit.set($any($event.target).value)" />
            </div>
          }
          @if (fixed()) {
            <div><span class="form-label d-block">{{ 'Sa case' | translate }}</span><strong class="d-block py-2">{{ cellOf(spot()!) }}</strong></div>
          } @else {
            <div>
              <label class="form-label" for="control-number">{{ 'Son numéro dans la notice' | translate }}</label>
              <input id="control-number" class="form-control" maxlength="8" autocomplete="off" aria-describedby="control-help" [value]="number()" (input)="number.set($any($event.target).value)" />
              <div id="control-help" class="form-text">{{ 'Cherchez « écriture », « write » ou « R/W » : 1, 40001, 0x0001…' | translate }}</div>
            </div>
          }
        </div>
        @if (!fixed()) {
          <div><button type="submit" class="btn" [class]="guesses() ? 'btn-plain' : 'btn-primary'" [disabled]="asking() || !number().trim()">
            <i class="bi bi-arrow-repeat me-2" aria-hidden="true"></i>{{ guesses() ? ('Relire' | translate) : ('Lire maintenant' | translate) }}</button></div>
        }
        @if (now(); as item) { <p class="kb-hint mb-0" role="status"><i class="bi bi-eye" aria-hidden="true"></i><span>{{ 'Elle vaut {{value}} en ce moment.' | translate: { value: nowText(item) } }}</span></p> }
        @if (trouble(); as text) { <div class="kb-alert mb-0" role="alert"><i class="bi bi-exclamation-triangle" aria-hidden="true"></i>{{ text }}</div> }
      </form>
    </section>

    @if (!fixed() && guesses(); as list) {
      <section class="card mb-0" [attr.aria-label]="'Ce que la machine répond' | translate" aria-live="polite">
        <div class="card-body d-grid gap-3">
          @if (readings().length) {
            <div>
              <h2 class="h3 mb-1">{{ kind() === 'number' ? ('Laquelle est son réglage actuel ?' | translate) : ('Quelle case ?' | translate) }}</h2>
              <p class="small text-secondary mb-0">{{ 'Lu à l’instant, rien n’est écrit. Comparez avec l’écran de la machine.' | translate }}</p>
            </div>
            <div class="kb-segments" role="group" [attr.aria-label]="'Les lectures possibles' | translate">
              @for (one of readings(); track one.key) {
                <button type="button" class="btn btn-plain kb-reading" [class.active]="picked()?.key === one.key" [attr.aria-pressed]="picked()?.key === one.key" (click)="picked.set(one)">
                  <strong class="d-block fs-4">{{ one.text }}</strong><span class="d-block small">{{ one.detail }}</span>
                </button>
              }
            </div>
          } @else { <p class="mb-0">{{ 'La machine répond, mais refuse ce numéro.' | translate }}</p> }
        </div>
      </section>
    }

    @if (spot(); as at) {
      <section class="card mb-0">
        <div class="card-body d-grid gap-3">
          @if (kind() === 'number') {
            <div>
              <h2 class="h3 mb-1">{{ 'Ses limites' | translate }}</h2>
              <p class="small text-secondary mb-0">{{ 'Personne, ni aucun automatisme, ne pourra les dépasser. Le boîtier les revérifie.' | translate }}</p>
            </div>
            <div class="kb-sense-words align-items-start">
              <div>
                <label class="form-label" for="control-min">{{ 'Jamais en dessous de' | translate }}</label>
                <input id="control-min" class="form-control" type="number" step="any" [value]="min() ?? ''" (input)="min.set(numberOf($event))" />
              </div>
              <div>
                <label class="form-label" for="control-max">{{ 'Jamais au-dessus de' | translate }}</label>
                <input id="control-max" class="form-control" type="number" step="any" [value]="max() ?? ''" (input)="max.set(numberOf($event))" />
              </div>
            </div>
          } @else if (!coil(at)) {
            <div>
              <h2 class="h3 mb-1">{{ 'Ce que la machine attend' | translate }}</h2>
              <p class="small text-secondary mb-0">{{ 'Écrit dans sa notice, à côté du numéro.' | translate }}</p>
            </div>
            <div class="kb-sense-words align-items-start">
              <div>
                <label class="form-label" for="control-on">{{ kind() === 'button' ? ("Pour l'appui" | translate) : ('Pour la marche' | translate) }}</label>
                <input id="control-on" class="form-control" type="number" step="1" [value]="on()" (input)="on.set(numberOf($event) ?? 1)" />
              </div>
              @if (kind() === 'switch') {
                <div>
                  <label class="form-label" for="control-off">{{ "Pour l'arrêt" | translate }}</label>
                  <input id="control-off" class="form-control" type="number" step="1" [value]="off()" (input)="off.set(numberOf($event) ?? 0)" />
                </div>
              }
            </div>
          }
          <div class="form-check form-switch">
            <input id="control-auto" class="form-check-input" type="checkbox" role="switch" [checked]="automated()" (change)="automated.set($any($event.target).checked)" />
            <label class="form-check-label" for="control-auto">{{ 'Utilisable par les automatismes' | translate }}<span class="d-block small text-secondary">{{ 'Une fois par minute au plus.' | translate }}</span></label>
          </div>
          <div class="form-check form-switch">
            <input id="control-ai" class="form-check-input" type="checkbox" role="switch" [checked]="assisted()" (change)="assisted.set($any($event.target).checked)" />
            <label class="form-check-label" for="control-ai">{{ 'Utilisable par Kiwa' | translate }}<span class="d-block small text-secondary">{{ 'Kiwa vous demande toujours votre accord.' | translate }}</span></label>
          </div>
          @if (problem(); as text) { <div class="kb-alert mb-0" role="alert"><i class="bi bi-exclamation-triangle" aria-hidden="true"></i>{{ text }}</div> }
          <div><button type="button" class="btn btn-primary" [disabled]="busy() || !ready()" (click)="finish()">{{ given()?.code ? ('Enregistrer' | translate) : ('Ajouter' | translate) }}</button></div>
        </div>
      </section>
    }
  `,
})
export class MachineControlForm implements OnInit {
  readonly way = input.required<MachineWay>();
  /** Celle que l'on modifie, ou que la fiche propose. Null : tout est à dire. */
  readonly given = input<MachineControl | null>(null);
  readonly busy = input(false);
  readonly problem = input<string | null>(null);
  readonly done = output<MachineControl>();

  private readonly http = inject(HttpClient);
  protected readonly kinds = kinds;
  protected readonly coil = isCoil;
  protected readonly fixed = computed(() => !!this.given());
  protected readonly kind = linkedSignal<ControlKind>(() => this.given()?.kind ?? 'switch');
  protected readonly name = linkedSignal(() => this.given()?.name ?? '');
  protected readonly unit = linkedSignal(() => this.given()?.unit ?? '');
  protected readonly min = linkedSignal<number | null>(() => this.given()?.min ?? null);
  protected readonly max = linkedSignal<number | null>(() => this.given()?.max ?? null);
  protected readonly on = linkedSignal(() => this.given()?.on ?? 1);
  protected readonly off = linkedSignal(() => this.given()?.off ?? 0);
  protected readonly automated = linkedSignal(() => this.given()?.automated ?? false);
  protected readonly assisted = linkedSignal(() => this.given()?.assisted ?? false);

  protected readonly number = signal('');
  protected readonly asking = signal(false);
  protected readonly trouble = signal<string | null>(null);
  protected readonly now = signal<TrialItem | null>(null);
  /** Une autre question rend les réponses d'avant sans objet. */
  protected readonly guesses = linkedSignal<unknown, { guesses: MachineGuess[]; unread: string[] } | null>({
    source: () => [this.kind(), this.number()], computation: () => null,
  });
  protected readonly picked = linkedSignal<unknown, { key: string; spot: string; factor: number } | null>({ source: this.guesses, computation: () => null });
  protected readonly spot = computed(() => this.given()?.spot ?? this.picked()?.spot ?? null);
  protected readonly ready = computed(() => !!this.name().trim() && (this.kind() !== 'number' || (this.min() !== null && this.max() !== null)));

  protected readonly readings = computed(() => {
    const answer = this.guesses();
    if (!answer) return [];
    const number = this.kind() === 'number';
    return [
      ...answer.guesses.map((g) => ({
        key: `${g.spot} ${g.factor}`, spot: g.spot, factor: g.factor, text: number ? withUnit(numberText(g.value, 3), this.unit()) : String(g.value),
        detail: `${this.cellOf(g.spot)}${number && g.factor < 1 ? ` · ${t('divisé par {{count}}', { count: Math.round(1 / g.factor) })}` : ''}`,
      })),
      // Un bouton s'écrit souvent sans se lire.
      ...(this.kind() === 'button' ? answer.unread.map((spot) => ({ key: spot, spot, factor: 1, text: '—', detail: `${this.cellOf(spot)} · ${t('ne se lit pas')}` })) : []),
    ];
  });

  ngOnInit(): void {
    const given = this.given();
    if (given?.kind === 'number') void this.look(given);
  }

  /** « réglage 259 » ou « contact 0 » : la table compte, deux cases peuvent porter le même numéro. */
  protected cellOf(spot: string): string {
    const number = spot.split(':')[1];
    return isCoil(spot) ? t('contact {{number}}', { number }) : t('réglage {{number}}', { number });
  }

  protected readonly nowText = trialText;

  protected numberOf(event: Event): number | null {
    const value = (event.target as HTMLInputElement).valueAsNumber;
    return Number.isFinite(value) ? value : null;
  }

  /** La valeur du moment, pour savoir si l'on parle de la bonne case. */
  private async look(given: MachineControl): Promise<void> {
    const rule = ruleOf(given.spot, { name: given.name, unit: given.unit, factor: given.factor, add: given.add, decimals: 3 });
    try {
      const trials = await firstValueFrom(this.http.post<{ values: { item: TrialItem | null }[] }>('/api/machines/try', { way: this.way(), values: [rule] }));
      this.now.set(trials.values[0]?.item ?? null);
    } catch { /* la machine se tait : la commande se décrit quand même */ }
  }

  protected async read(): Promise<void> {
    if (this.asking() || this.fixed() || !this.number().trim()) return;
    this.asking.set(true);
    this.trouble.set(null);
    try {
      const answer = await firstValueFrom(this.http.post<{ silent: boolean; guesses: MachineGuess[]; unread: string[] }>('/api/machines/guess', {
        way: this.way(), number: this.number(), measure: null, unit: null, state: this.kind() !== 'number', writable: true,
      }));
      if (answer.silent) this.trouble.set(t('La machine ne répond pas.'));
      else this.guesses.set(answer);
    } catch (error) {
      this.trouble.set(errorMessage(error));
    } finally {
      this.asking.set(false);
    }
  }

  protected finish(): void {
    const number = this.kind() === 'number';
    this.done.emit({
      spot: this.spot()!, name: this.name().trim(), kind: this.kind(), unit: number ? this.unit().trim() || null : null,
      factor: this.given()?.factor ?? this.picked()?.factor ?? 1, add: this.given()?.add ?? 0,
      min: number ? this.min() : null, max: number ? this.max() : null, on: Math.round(this.on()), off: Math.round(this.off()),
      automated: this.automated(), assisted: this.assisted(), code: this.given()?.code ?? null,
    });
  }
}
