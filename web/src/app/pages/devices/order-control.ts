import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, input, linkedSignal, signal } from '@angular/core';
import { Order, OrderParameter, Values, defaults, settingOf, summary, valueText, withChoices } from '../../core/catalog';
import { OrderFields } from './order-fields';
import { TranslatePipe } from '@ngx-translate/core';

/**
 * Un ordre, dessiné d'après sa description dans le catalogue : un bouton, un curseur, une bascule, ou un petit
 * formulaire. Un réglage simple est envoyé dès qu'on le change ; un formulaire attend son bouton.
 */
@Component({
  selector: 'kiwibi-order',
  imports: [NgTemplateOutlet, OrderFields, TranslatePipe],
  templateUrl: './order-control.html',
})
export class OrderControl {
  readonly order = input.required<Order>();
  /** L'état annoncé par la carte. */
  readonly state = input.required<Values>();
  /** L'appareil, pour qu'une IA puisse proposer un dessin. */
  readonly device = input<string | null>(null);
  readonly locked = input(false);
  readonly disabled = input(false);
  /** Le formulaire seul : son nom est déjà écrit au-dessus, dans un onglet ou en titre. */
  readonly bare = input(false);
  /** Change quand un ordre n'a pas abouti : on revient alors à ce que la carte annonce. */
  readonly rejected = input<string | null>(null);
  /** Envoie l'ordre. Rend faux s'il n'est pas parti. */
  readonly send = input.required<(order: Order, data: Values) => Promise<boolean>>();

  /** L'ordre, avec les choix propres à cette carte. */
  protected readonly shown = computed(() => withChoices(this.order(), this.state()));

  protected readonly valueText = valueText;

  // Relu à chaque annonce, mais ne compte que s'il a changé : sinon une saisie en cours serait effacée.
  protected readonly setting = computed(() => settingOf(this.order(), this.state()), {
    equal: (a, b) => JSON.stringify(a) === JSON.stringify(b),
  });
  private readonly attempt = signal(0);
  private readonly origin = computed(() => ({
    code: this.order().code, setting: this.setting(), rejected: this.rejected(), attempt: this.attempt(),
  }));
  /** Ce qui est à l'écran : les valeurs en vigueur, ou celles que l'on est en train de choisir. */
  protected readonly draft = linkedSignal<{ code: string }, Values>({
    source: this.origin,
    computation: ({ code }, previous) =>
      this.setting() ?? { ...this.empty(), ...(previous?.source.code === code ? this.chosen(previous.value) : {}) },
  });
  protected readonly text = computed(() => summary(this.shown(), this.setting() ?? {}));

  /** Le seul paramètre d'un réglage, envoyé dès qu'il change. Null s'il faut un formulaire. */
  protected readonly immediate = computed(() => {
    const [first, ...others] = this.shown().parameters;
    if (!first || others.length) return null;
    const simple =
      first.kind === 'switch' || first.kind === 'choice' || (first.kind === 'number' && first.min !== null && first.max !== null);
    // Une lampe dont on ignore l'état garde ses deux boutons ; un curseur sans valeur, lui, mentirait.
    return simple && (this.setting() || (first.kind === 'choice' && first.choices.length <= 3)) ? first : null;
  });

  /** Trop haut pour rester ouvert : on le déplie quand on veut dessiner. */
  protected readonly draws = computed(() => this.order().parameters.some((p) => p.kind === 'drawing'));
  /** Le navigateur réclame lui-même un champ vide, mais pas un dessin. */
  protected readonly blank = computed(() =>
    this.order().parameters.some((p) => p.kind === 'drawing' && p.required && !this.draft()[p.code]),
  );

  protected set(parameter: OrderParameter, value: string): void {
    this.draft.update((draft) => ({ ...draft, [parameter.code]: value }));
  }

  protected async apply(parameter: OrderParameter, value: string): Promise<void> {
    this.set(parameter, value);
    await this.submit();
  }

  protected async submit(): Promise<void> {
    const sent = await this.send()(this.order(), this.draft());
    // Un message parti laisse la place au suivant ; un réglage, lui, attend d'être confirmé par la carte.
    if (sent ? !this.setting() : this.immediate()) this.attempt.update((n) => n + 1);
  }

  /** La carte peut être réglée, sur place, sur une valeur absente de la liste. */
  protected unlisted(parameter: OrderParameter): boolean {
    return !parameter.choices.some((c) => c.code === this.draft()[parameter.code]);
  }

  /** Après un envoi, une liste déroulante reste sur son choix ; seul ce qui est écrit ou dessiné s'efface. */
  private chosen(values: Values): Values {
    if (this.immediate()) return {};
    const choices = this.shown().parameters.filter((p) => p.kind === 'choice');
    return Object.fromEntries(choices.map((p) => [p.code, values[p.code]]));
  }

  private empty(): Values {
    return this.immediate() ? {} : defaults(this.shown());
  }
}
