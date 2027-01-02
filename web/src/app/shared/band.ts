import { TranslatePipe } from '@ngx-translate/core';
import { Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';

/** Le bandeau en haut d'une page : titre, fil d'Ariane (caché sur téléphone, sauf le retour à la page parente). */
@Component({
  selector: 'kiwibi-band',
  imports: [TranslatePipe, RouterLink],
  template: `
    <div class="kb-band">
      <h1>{{ heading() }}</h1>
      <!-- Sur téléphone, il ne répète pas le titre : seul reste le retour à la page parente. -->
      @if (crumbs()) {
      <nav [attr.aria-label]="'Fil d\\'Ariane' | translate" [class.kb-crumb-back]="!!parent()">
        <ol class="breadcrumb">
          <li class="breadcrumb-item"><a routerLink="/">{{ home() }}</a></li>
          @if (parent(); as page) {
            <li class="breadcrumb-item"><a [routerLink]="page.link" [queryParams]="page.params">{{ page.name }}</a></li>
          }
          <li class="breadcrumb-item active" aria-current="page">{{ heading() }}</li>
        </ol>
      </nav>
      }
      <!-- Un geste qui vaut pour toute la page. -->
      <ng-content />
    </div>
  `,
})
export class Band {
  readonly heading = input.required<string>();
  readonly parent = input<{ name: string; link: string; params?: Record<string, string | undefined> }>();
  /** Le premier maillon du fil d'Ariane. */
  readonly home = input('Kiwibi');
  /** Faux : pas de fil d'Ariane. L'accueil n'est sous aucune page, son bouton prend la place. */
  readonly crumbs = input(true);
}
