import { Component, computed, inject, input, linkedSignal } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { Assistant, guidePage } from '../../core/assistant';
import { GuideCard, guideCards } from '../../core/guides';
import { language } from '../../core/locale';
import { Session } from '../../core/session';
import { t } from '../../core/translation';
import { Band } from '../../shared/band';
import { SearchBox } from '../../shared/search-box';
import { matches } from '../../shared/search/search';

/** « Aide » : ce que l'on veut installer, puis son guide. */
@Component({
  imports: [Band, NgTemplateOutlet, RouterLink, SearchBox, TranslatePipe],
  template: `
    <kiwibi-band [heading]="'Aide' | translate" />
    <div class="kb-content kb-guide">
      <div>
        <h2 class="h3 mb-1">{{ 'Que voulez-vous installer ?' | translate }}</h2>
        <p class="text-secondary mb-0">{{ 'Un guide pas à pas, avec des schémas. Aucune connaissance nécessaire.' | translate }}</p>
      </div>
      <kiwibi-search [hint]="'Une marque, un objet : ampoule, Shelly…' | translate" [value]="query()" (search)="query.set($event)" />
      <div class="kb-ways" aria-live="polite">
        @for (card of found(); track card.code) {
          @if (outside(card); as page) {
            <a [href]="page" target="_blank" rel="noopener">
              <ng-container [ngTemplateOutlet]="inside" [ngTemplateOutletContext]="{ $implicit: card }" />
              <i class="bi bi-box-arrow-up-right ms-auto" aria-hidden="true"></i><span class="visually-hidden">{{ '(nouvel onglet)' | translate }}</span>
            </a>
          } @else {
            <a [routerLink]="['/help', card.code]">
              <ng-container [ngTemplateOutlet]="inside" [ngTemplateOutletContext]="{ $implicit: card }" />
              <i class="bi bi-chevron-right ms-auto" aria-hidden="true"></i>
            </a>
          }
        } @empty {
          <p class="kb-guide-none">{{ 'Pas encore de guide à ce nom. Essayez un autre mot, ou regardez dans le guide complet.' | translate }}</p>
        }
      </div>
      <ng-template #inside let-card>
        <span class="kb-kind large" [class]="card.color"><i class="bi" [class]="card.icon" aria-hidden="true"></i></span>
        <span class="kb-shrink"><strong>{{ card.name | translate }}</strong><small>{{ card.detail | translate }}</small></span>
      </ng-template>
      <section class="card mb-0" aria-labelledby="else">
        <div class="card-body">
          <h3 id="else" class="h5">{{ 'Autre chose ?' | translate }}</h3>
          <div class="d-flex flex-wrap gap-2 mt-3">
            <a class="btn btn-plain" [href]="manual()" target="_blank" rel="noopener"><i class="bi bi-book me-2" aria-hidden="true"></i>{{ 'Guide complet de Kiwibi' | translate }}</a>
            @if (assistant.available()) {
              <button type="button" class="btn btn-plain" (click)="ask()"><i class="bi bi-chat-dots me-2" aria-hidden="true"></i>{{ 'Demander à Kiwa' | translate }}</button>
            }
            @if (session.member()) {
              <a class="btn btn-plain" routerLink="/support"><i class="bi bi-life-preserver me-2" aria-hidden="true"></i>{{ 'Écrire au support' | translate }}</a>
            }
          </div>
        </div>
      </section>
    </div>
  `,
})
export class GuidesPage {
  /** Ce que l'on cherche, venu de l'adresse. */
  readonly q = input<string>();

  protected readonly session = inject(Session);
  protected readonly assistant = inject(Assistant);
  protected readonly query = linkedSignal(() => this.q() ?? '');
  protected readonly found = computed(() => guideCards.filter((card) =>
    !this.query().trim() || matches({ name: t(card.name), detail: `${t(card.detail)} ${t(card.words)}` }, this.query())));
  protected readonly manual = computed(() => guidePage(language() === 'en' ? 'User-guide' : 'Guide-fonctionnel'));

  protected outside(card: GuideCard): string | null {
    return card.page ? guidePage(card.page[language() === 'en' ? 1 : 0]) : null;
  }

  protected ask(): void {
    this.assistant.want(t('Comment installer un nouvel appareil ?'));
  }
}
