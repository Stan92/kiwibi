import { HttpClient } from '@angular/common/http';
import { Component, OnInit, inject, signal } from '@angular/core';
import type { OrderParameter } from '@kiwibi/core/catalog';
import { DialogBase } from '@kiwibi/shared/dialog-base';
import { DialogFrame } from '@kiwibi/shared/dialog-frame';
import { firstValueFrom } from 'rxjs';
import { mark, t } from '@kiwibi/core/translation';
import { TranslatePipe } from '@ngx-translate/core';
import { CatalogOrder, OrderNames, OrderRow, describeUses } from '../../core/models';

type Kind = OrderParameter['kind'];

/** Les sortes proposées ; dessin et stations demandent du code dans Kiwibi et dans les cartes. */
const kinds: { code: Kind; name: string }[] = [
  { code: 'switch', name: mark('Bascule (marche / arrêt)') },
  { code: 'number', name: mark('Nombre') },
  { code: 'choice', name: mark('Choix dans une liste') },
  { code: 'text', name: mark('Texte') },
  { code: 'time', name: mark('Heure') },
  { code: 'days', name: mark('Jours de la semaine') },
  { code: 'color', name: mark('Couleur') },
];
const coded: Record<string, string> = { drawing: mark('Dessin'), stations: mark('Stations de radio') };

const texts = {
  add: mark('Ajouter un ordre'),
  edit: mark('Modifier un ordre'),
  save: mark('Enregistrer'),
  confirmAdd: mark('Ajouter'),
  parameter: (n: number) => t('Paramètre {{number}}', { number: n }),
  choiceCode: (n: number) => t('Code du choix {{number}}', { number: n }),
  choiceName: (n: number) => t('Nom du choix {{number}}', { number: n }),
  choiceEnglish: (n: number) => t('Nom du choix {{number}} en anglais', { number: n }),
  removeChoice: (n: number) => t('Retirer le choix {{number}}', { number: n }),
};

interface DraftChoice {
  code: string;
  name: string;
  english: string;
}

interface Draft extends Omit<OrderParameter, 'choices'> {
  choices: DraftChoice[];
  english: string;
  /** Il sert déjà : son code et sa sorte ne changent plus, ses choix restent. */
  locked: boolean;
  lockedChoices: string[];
}

/** Ajouter ou modifier un ordre et ses paramètres. Le code ne change jamais. */
@Component({
  imports: [DialogFrame, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="(row ? texts.edit : texts.add) | translate" [label]="(row ? texts.save : texts.confirmAdd) | translate"
      [busy]="busy()" [error]="error()" (save)="save()" (cancel)="close()">
      <div class="row g-3">
        <div class="col-md-6">
          <label class="form-label" for="order-code">{{ 'Code' | translate }}</label>
          <input id="order-code" class="form-control kb-code" [value]="code()" [disabled]="!!row" autocomplete="off" spellcheck="false"
            (input)="code.set(text($event))" />
        </div>
        <div class="col-md-6">
          <label class="form-label" for="order-lifetime">{{ 'Validité (secondes)' | translate }}</label>
          <input id="order-lifetime" type="number" min="5" max="86400" class="form-control" [value]="lifetime()" (input)="lifetime.set(number($event) ?? 0)" />
          <p class="form-text mb-0">{{ "Passé ce délai, une carte hors ligne ne l'exécute plus." | translate }}</p>
        </div>
        <div class="col-md-6">
          <label class="form-label" for="order-name">{{ 'Nom' | translate }}</label>
          <input id="order-name" class="form-control" maxlength="60" [value]="name()" autocomplete="off" (input)="name.set(text($event))" />
        </div>
        <div class="col-md-6">
          <label class="form-label" for="order-name-en">{{ 'Nom en anglais' | translate }}</label>
          <input id="order-name-en" class="form-control" maxlength="60" lang="en" [value]="englishName()" autocomplete="off" (input)="englishName.set(text($event))" />
        </div>
        <div class="col-md-6">
          <label class="form-label" for="order-group">{{ 'Groupe' | translate }}</label>
          <input id="order-group" class="form-control" maxlength="40" [value]="group()" autocomplete="off" (input)="group.set(text($event))" />
          <p class="form-text mb-0">{{ "« Radio », « Réveils »… Vide : avec l'appareil." | translate }}</p>
        </div>
        <div class="col-md-6">
          <label class="form-label" for="order-group-en">{{ 'Groupe en anglais' | translate }}</label>
          <input id="order-group-en" class="form-control" maxlength="40" lang="en" [value]="englishGroup()" [disabled]="!group().trim()" autocomplete="off"
            (input)="englishGroup.set(text($event))" />
          <p class="form-text mb-0">{{ 'Commun à tous les ordres de ce groupe.' | translate }}</p>
        </div>
        <div class="col-md-6">
          <label class="form-label" for="order-warning">{{ "Avertissement avant l'envoi" | translate }}</label>
          <input id="order-warning" class="form-control" maxlength="200" [value]="warning()" autocomplete="off" (input)="warning.set(text($event))" />
        </div>
        <div class="col-md-6">
          <label class="form-label" for="order-warning-en">{{ 'Avertissement en anglais' | translate }}</label>
          <input id="order-warning-en" class="form-control" maxlength="200" lang="en" [value]="englishWarning()" [disabled]="!warning().trim()" autocomplete="off"
            (input)="englishWarning.set(text($event))" />
        </div>
        <div class="col-12 form-check ms-2">
          <input id="order-resend" type="checkbox" class="form-check-input" [checked]="canResend()" (change)="canResend.set(checked($event))" />
          <label class="form-check-label" for="order-resend">{{ 'Peut être renvoyé tel quel' | translate }}</label>
        </div>
      </div>

      <p class="form-text mt-2 mb-0">{{ 'Un nom laissé vide en anglais est montré en français.' | translate }}</p>

      <h3 class="h4 mt-4">{{ 'Paramètres' | translate }}</h3>
      @if (used) {
        <p class="form-text">{{ 'Il sert déjà ({{uses}}) : ses paramètres et leurs choix restent ; on peut en ajouter, facultatifs.' | translate: { uses: used } }}</p>
      }
      @for (p of params(); track $index; let i = $index) {
        <fieldset class="kb-param" [attr.aria-label]="texts.parameter(i + 1)">
          <div class="row g-2">
            <div class="col-md-3">
              <label class="form-label" [for]="'param-code-' + i">{{ 'Code' | translate }}</label>
              <input [id]="'param-code-' + i" class="form-control kb-code" [value]="p.code" [disabled]="p.locked" spellcheck="false" autocomplete="off"
                (input)="change(i, { code: text($event) })" />
            </div>
            <div class="col-md-3">
              <label class="form-label" [for]="'param-name-' + i">{{ 'Nom' | translate }}</label>
              <input [id]="'param-name-' + i" class="form-control" maxlength="60" [value]="p.name" autocomplete="off" (input)="change(i, { name: text($event) })" />
            </div>
            <div class="col-md-3">
              <label class="form-label" [for]="'param-name-en-' + i">{{ 'Nom en anglais' | translate }}</label>
              <input [id]="'param-name-en-' + i" class="form-control" maxlength="60" lang="en" [value]="p.english" autocomplete="off"
                (input)="change(i, { english: text($event) })" />
            </div>
            <div class="col-md-3">
              <label class="form-label" [for]="'param-kind-' + i">{{ 'Sorte' | translate }}</label>
              @if (coded[p.kind]; as fixed) {
                <input [id]="'param-kind-' + i" class="form-control" [value]="fixed | translate" disabled />
              } @else {
                <select [id]="'param-kind-' + i" class="form-select" [disabled]="p.locked" (change)="change(i, { kind: $any(text($event)) })">
                  @for (k of kinds; track k.code) {
                    <option [value]="k.code" [selected]="k.code === p.kind">{{ k.name | translate }}</option>
                  }
                </select>
              }
            </div>
            @if (p.kind === 'number' || p.kind === 'text') {
              @if (p.kind === 'number') {
                <div class="col-4">
                  <label class="form-label" [for]="'param-min-' + i">{{ 'Minimum' | translate }}</label>
                  <input [id]="'param-min-' + i" type="number" class="form-control" [value]="p.min ?? ''" (input)="change(i, { min: number($event) })" />
                </div>
              }
              <div class="col-4">
                <label class="form-label" [for]="'param-max-' + i">@if (p.kind === 'text') {{{ 'Longueur maximale' | translate }}} @else {{{ 'Maximum' | translate }}}</label>
                <input [id]="'param-max-' + i" type="number" class="form-control" [value]="p.max ?? ''" (input)="change(i, { max: number($event) })" />
              </div>
              @if (p.kind === 'number') {
                <div class="col-4">
                  <label class="form-label" [for]="'param-unit-' + i">{{ 'Unité' | translate }}</label>
                  <input [id]="'param-unit-' + i" class="form-control" maxlength="12" [value]="p.unit ?? ''" (input)="change(i, { unit: text($event) })" />
                </div>
              } @else {
                <div class="col-8">
                  <label class="form-label" [for]="'param-from-' + i">{{ 'Choix annoncés par la carte' | translate }}</label>
                  <input [id]="'param-from-' + i" class="form-control kb-code" [value]="p.choicesFrom ?? ''" spellcheck="false"
                    (input)="change(i, { choicesFrom: text($event) })" />
                  <p class="form-text mb-0">{{ 'Facultatif : le réglage où la carte donne la liste, une valeur par ligne.' | translate }}</p>
                </div>
              }
            }
            @if (p.kind === 'choice') {
              <div class="col-12">
                <span class="form-label d-block">{{ 'Choix' | translate }}</span>
                @for (c of p.choices; track $index; let j = $index) {
                  <div class="d-flex gap-2 mb-2">
                    <input class="form-control kb-code" [attr.aria-label]="texts.choiceCode(j + 1)" [value]="c.code" spellcheck="false"
                      [disabled]="p.lockedChoices.includes(c.code)" (input)="changeChoice(i, j, { code: text($event) })" />
                    <input class="form-control" [attr.aria-label]="texts.choiceName(j + 1)" [value]="c.name" (input)="changeChoice(i, j, { name: text($event) })" />
                    <input class="form-control" lang="en" [attr.aria-label]="texts.choiceEnglish(j + 1)" [placeholder]="'En anglais' | translate" [value]="c.english"
                      (input)="changeChoice(i, j, { english: text($event) })" />
                    @if (!p.lockedChoices.includes(c.code)) {
                      <button type="button" class="btn btn-plain" [attr.aria-label]="texts.removeChoice(j + 1)" (click)="removeChoice(i, j)">
                        <i class="bi bi-x-lg" aria-hidden="true"></i>
                      </button>
                    }
                  </div>
                }
                <button type="button" class="btn btn-plain btn-sm" (click)="addChoice(i)"><i class="bi bi-plus-lg" aria-hidden="true"></i> {{ 'Ajouter un choix' | translate }}</button>
              </div>
            }
            <div class="col-12 d-flex align-items-center justify-content-between">
              <div class="form-check">
                <input [id]="'param-required-' + i" type="checkbox" class="form-check-input" [checked]="p.required" [disabled]="p.locked"
                  (change)="change(i, { required: checked($event) })" />
                <label class="form-check-label" [for]="'param-required-' + i">{{ 'Obligatoire' | translate }}</label>
              </div>
              @if (!p.locked) {
                <button type="button" class="btn btn-plain btn-sm text-danger" (click)="remove(i)">{{ 'Retirer ce paramètre' | translate }}</button>
              }
            </div>
          </div>
        </fieldset>
      } @empty {
        <p class="text-secondary">{{ 'Aucun paramètre : un simple bouton.' | translate }}</p>
      }
      <button type="button" class="btn btn-plain" (click)="add()"><i class="bi bi-plus-lg" aria-hidden="true"></i> {{ 'Ajouter un paramètre' | translate }}</button>
    </kiwibi-dialog>
  `,
  styles: `.kb-param { border: 1px solid var(--kb-border); border-radius: 6px; padding: .75rem; margin-bottom: .75rem; }`,
})
export class OrderDialog extends DialogBase implements OnInit {
  /** Null : un ajout. */
  row: OrderRow | null = null;

  private readonly http = inject(HttpClient);
  protected readonly texts = texts;
  protected readonly kinds = kinds;
  protected readonly coded = coded;
  protected readonly code = signal('');
  protected readonly name = signal('');
  protected readonly group = signal('');
  protected readonly warning = signal('');
  protected readonly englishName = signal('');
  protected readonly englishGroup = signal('');
  protected readonly englishWarning = signal('');
  protected readonly lifetime = signal(60);
  protected readonly canResend = signal(false);
  protected readonly params = signal<Draft[]>([]);
  /** Ce qui s'en sert, à l'affichage : suit la langue. */
  protected get used(): string {
    return this.row?.uses.length ? describeUses(this.row.uses) : '';
  }

  ngOnInit(): void {
    if (!this.row) return;
    const o = this.row.order;
    const used = this.row.uses.length > 0;
    this.code.set(o.code);
    this.name.set(o.name);
    this.group.set(o.group ?? '');
    this.warning.set(o.warning ?? '');
    this.lifetime.set(o.lifetimeSeconds);
    this.canResend.set(o.canResend);
    const english = this.row.english;
    this.englishName.set(english.name ?? '');
    this.englishGroup.set(english.group ?? '');
    this.englishWarning.set(english.warning ?? '');
    this.params.set(o.parameters.map((p) => {
      const names = english.parameters?.[p.code];
      return {
        ...p, english: names?.name ?? '',
        choices: p.choices.map((c) => ({ ...c, english: names?.choices?.[c.code] ?? '' })),
        locked: used, lockedChoices: used ? p.choices.map((c) => c.code) : [],
      };
    }));
  }

  protected text(event: Event): string {
    return (event.target as HTMLInputElement).value;
  }

  protected number(event: Event): number | null {
    const value = (event.target as HTMLInputElement).value;
    return value === '' ? null : Number(value);
  }

  protected checked(event: Event): boolean {
    return (event.target as HTMLInputElement).checked;
  }

  protected change(i: number, patch: Partial<Draft>): void {
    this.params.update((all) => all.map((p, k) => {
      if (k !== i) return p;
      const next = { ...p, ...patch };
      // Une liste vide à remplir dès qu'on choisit « Choix ».
      if (patch.kind === 'choice' && !next.choices.length) next.choices = [{ code: '', name: '', english: '' }];
      return next;
    }));
  }

  protected add(): void {
    this.params.update((all) => [...all, {
      code: '', name: '', english: '', kind: 'switch', required: !this.used, min: null, max: null, choices: [], unit: null, choicesFrom: null,
      locked: false, lockedChoices: [],
    }]);
  }

  protected remove(i: number): void {
    this.params.update((all) => all.filter((_, k) => k !== i));
  }

  protected addChoice(i: number): void {
    this.change(i, { choices: [...this.params()[i].choices, { code: '', name: '', english: '' }] });
  }

  protected changeChoice(i: number, j: number, patch: Partial<DraftChoice>): void {
    this.change(i, { choices: this.params()[i].choices.map((c, k) => (k === j ? { ...c, ...patch } : c)) });
  }

  protected removeChoice(i: number, j: number): void {
    this.change(i, { choices: this.params()[i].choices.filter((_, k) => k !== j) });
  }

  protected save(): Promise<void> {
    return this.run(async () => {
      const body: Partial<CatalogOrder> = {
        code: this.code().trim(), name: this.name(), group: this.group(), warning: this.warning(),
        lifetimeSeconds: this.lifetime(), canResend: this.canResend(),
        parameters: this.params().map(({ locked, lockedChoices, english, ...p }) => ({
          ...p, code: p.code.trim(), unit: p.kind === 'number' ? p.unit || null : null,
          choicesFrom: p.kind === 'text' ? p.choicesFrom || null : null,
          min: p.kind === 'number' ? p.min : null, max: p.kind === 'number' || p.kind === 'text' ? p.max : null,
          choices: p.kind === 'choice' ? p.choices.map((c) => ({ code: c.code.trim(), name: c.name.trim() })) : [],
        })),
      };
      const english: OrderNames = {
        name: this.englishName(), group: this.englishGroup(), warning: this.englishWarning(),
        parameters: Object.fromEntries(this.params().map((p) => [p.code.trim(), {
          name: p.english,
          choices: Object.fromEntries(p.kind === 'choice' ? p.choices.map((c) => [c.code.trim(), c.english]) : []),
        }])),
      };
      const sent = { order: body, english };
      await firstValueFrom(this.row ? this.http.put(`/api/catalog/orders/${this.row.order.code}`, sent) : this.http.post('/api/catalog/orders', sent));
    });
  }
}
