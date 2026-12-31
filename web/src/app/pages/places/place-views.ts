import { Component } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';

/** « Lieux et carte » : la même page, en liste ou sur la carte. */
@Component({
  selector: 'kiwibi-place-views',
  imports: [RouterLink, RouterLinkActive, TranslatePipe],
  template: `
    <nav class="btn-group" [attr.aria-label]="'Montrer les lieux' | translate">
      <a class="btn btn-plain" routerLink="/places" routerLinkActive="active" ariaCurrentWhenActive="page"><i class="bi bi-list-ul me-2" aria-hidden="true"></i>{{ 'Liste' | translate }}</a>
      <a class="btn btn-plain" routerLink="/map" routerLinkActive="active" ariaCurrentWhenActive="page"><i class="bi bi-map me-2" aria-hidden="true"></i>{{ 'Carte' | translate }}</a>
    </nav>
  `,
})
export class PlaceViews {}
