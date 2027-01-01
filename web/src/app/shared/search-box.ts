import { TranslatePipe } from '@ngx-translate/core';
import { Component, DestroyRef, inject, input, output } from '@angular/core';

/** Un champ de recherche, qui attend une courte pause dans la frappe avant d'interroger le serveur. */
@Component({
  selector: 'kiwibi-search',
  imports: [TranslatePipe],
  template: `
    <label class="form-label" [for]="fieldId()">{{ 'Rechercher' | translate }}</label>
    <input
      [id]="fieldId()" type="search" class="form-control" maxlength="100"
      [placeholder]="hint()" [value]="value()" (input)="wait($any($event.target).value)"
    />
  `,
})
export class SearchBox {
  readonly hint = input.required<string>();
  /** À changer quand deux champs peuvent se trouver ensemble : une page et une fenêtre. */
  readonly fieldId = input('search');
  /** Le texte de départ, par exemple venu de la recherche globale. */
  readonly value = input('');
  readonly search = output<string>();
  private timer: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    inject(DestroyRef).onDestroy(() => clearTimeout(this.timer));
  }

  protected wait(text: string): void {
    clearTimeout(this.timer);
    this.timer = setTimeout(() => this.search.emit(text.trim()), 300);
  }
}
