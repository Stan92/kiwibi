import { Component, inject } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { Search } from './search';

/** La loupe de la barre du haut, sur tous les écrans. */
@Component({
  selector: 'kiwibi-search-button',
  imports: [TranslatePipe],
  template: `
    <button
      type="button" class="btn" [attr.aria-label]="'Rechercher (Ctrl+K)' | translate" [title]="'Rechercher (Ctrl+K)' | translate"
      aria-haspopup="dialog" (click)="search.open()"
    >
      <i class="bi bi-search" aria-hidden="true"></i>
    </button>
  `,
})
export class SearchButton {
  protected readonly search = inject(Search);
}
