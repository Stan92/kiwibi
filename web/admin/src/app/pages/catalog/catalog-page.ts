import { httpResource } from '@angular/common/http';
import { Component, computed, inject, input } from '@angular/core';
import { Router } from '@angular/router';
import { latest } from '@kiwibi/core/latest';
import { Band } from '@kiwibi/shared/band';
import { Tab, TabBar } from '@kiwibi/shared/tab-bar';
import { t } from '@kiwibi/core/translation';
import { TranslatePipe } from '@ngx-translate/core';
import { CatalogCounts } from '../../core/models';
import { OperatorSession } from '../../core/session';
import { CatalogList, CatalogPart } from './catalog-list';
import { CompatibleTab } from './compatible-tab';

/** Le vocabulaire commun de Kiwibi : ce que les cartes envoient et reçoivent. */
@Component({
  imports: [Band, TabBar, CatalogList, CompatibleTab, TranslatePipe],
  template: `
    <kiwibi-band [heading]="'Catalogue' | translate" [home]="'Administration' | translate" />
    <div class="kb-content">
      <p class="text-secondary">
        {{ active() === 'compatible' ? ("Ce que disent « Aide » et « Ajouter » quand un client cherche une marque ou un modèle du commerce." | translate) : ("Le vocabulaire commun des cartes : leurs noms, unités et ordres s'affichent ainsi chez tous les clients. Kiwibi prend un changement en compte aussitôt. Un code ne change jamais : les cartes l'envoient." | translate) }}
      </p>
      <kiwibi-tab-bar [label]="'Parties du catalogue' | translate" [tabs]="tabs()" [active]="active()" (choose)="open($event)" />
      <div role="tabpanel" [id]="'panel-' + active()" [attr.aria-labelledby]="'tab-' + active()">
        @if (part(); as shown) {
          <kiwibi-catalog-list [part]="shown" (changed)="counts.reload()" />
        } @else {
          <kiwibi-compatible-tab />
        }
      </div>
    </div>
  `,
})
export class CatalogPage {
  readonly tab = input<string>();
  private readonly router = inject(Router);
  private readonly session = inject(OperatorSession);
  protected readonly counts = httpResource<CatalogCounts>(() => '/api/catalog/counts');
  private readonly known = latest(this.counts);

  protected readonly tabs = computed<readonly Tab[]>(() => {
    const c = this.known();
    return [
      { code: 'measures', name: t('@catalog-measures-tab'), icon: 'bi-thermometer-half', count: c?.measures },
      { code: 'events', name: t('Événements'), icon: 'bi-lightning', count: c?.events },
      { code: 'orders', name: t('Ordres'), icon: 'bi-send', count: c?.orders },
      ...(this.session.isSuper() ? [{ code: 'compatible', name: t('Appareils compatibles'), icon: 'bi-bag-check' }] : []),
    ];
  });
  protected readonly active = computed(() => this.tabs().find((tab) => tab.code === this.tab())?.code ?? 'measures');
  protected readonly part = computed(() => (this.active() === 'compatible' ? null : (this.active() as CatalogPart)));

  protected open(tab: string): void {
    void this.router.navigate([], { queryParams: { tab }, replaceUrl: true });
  }
}
