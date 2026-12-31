import { Component, computed, inject, input, output } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { Assistant, maxQuestion } from '../../core/assistant';
import { Recipe, RecipeWorld, possible, recipes, recipesFor } from '../../core/recipes';
import { Session } from '../../core/session';
import { mark } from '../../core/translation';
import { Dictate } from '../../shared/dictate';

/** La première étape : dire ce que l'on veut à Kiwa, ou choisir une idée que ses appareils permettent. */
@Component({
  selector: 'kiwibi-idea-list',
  imports: [Dictate, TranslatePipe],
  templateUrl: './idea-list.html',
})
export class IdeaList {
  readonly assistant = input.required<Assistant>();
  readonly world = input.required<RecipeWorld>();
  /** Les idées d'un seul appareil, depuis sa fiche. */
  readonly device = input<string>();
  /** Il a au moins une commande à programmer. */
  readonly commands = input(false);

  readonly pick = output<Recipe>();
  readonly ask = output<string>();
  readonly plan = output();
  readonly compose = output();

  protected readonly session = inject(Session);
  protected readonly maxQuestion = maxQuestion;
  protected readonly choose = mark('Ou choisissez, avec vos appareils');
  protected readonly ready = mark("Prêt à l'emploi, avec vos appareils");
  protected readonly forDevice = mark('Que faire avec cet appareil ?');

  // Un scénario ne se crée pas pendant une assistance.
  private readonly open = computed(() => recipes.filter((recipe) => recipe.makes !== 'scenario' || this.session.member()));
  protected readonly ideas = computed(() => {
    const [world, device] = [this.world(), this.device()];
    const suited = device ? recipesFor(device, world) : null;
    return this.open().filter((recipe) => (suited ? suited.includes(recipe) : possible(recipe, world)));
  });
  protected readonly others = computed(() => (this.device() ? [] : this.open().filter((recipe) => !possible(recipe, this.world()))));

  protected send(field: HTMLInputElement): void {
    const question = field.value.trim();
    if (question && !this.assistant().busy()) this.ask.emit(question);
  }
}
