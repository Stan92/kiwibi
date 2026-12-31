import { httpResource } from '@angular/common/http';
import { Component, computed, inject, input } from '@angular/core';
import { Router } from '@angular/router';
import { latest } from '@kiwibi/core/latest';
import { Band } from '@kiwibi/shared/band';
import { Tab, TabBar } from '@kiwibi/shared/tab-bar';
import { t } from '@kiwibi/core/translation';
import { TranslatePipe } from '@ngx-translate/core';
import { CatalogCounts } from '../../core/models';
import { CatalogList, CatalogPart } from './catalog-list';

/** Le vocabulaire commun de Kiwibi : ce que les cartes envoient et reçoivent. */
@Component({
  imports: [Band, TabBar, CatalogList, TranslatePipe],
  template: `
    <kiwibi-band [heading]="'Catalogue' | translate" [home]="'Administration' | translate" />
    <div class="kb-content">
      <p class="text-secondary">
        {{ "Le vocabulaire commun des cartes : leurs noms, unités et ordres s'affichent ainsi chez tous les clients. Kiwibi prend un changement en compte aussitôt. Un code ne change jamais : les cartes l'envoient." | translate }}
      </p>
      <kiwibi-tab-bar [label]="'Parties du catalogue' | translate" [tabs]="tabs()" [active]="active()" (choose)="open($event)" />
      <div role="tabpanel" [id]="'panel-' + active()" [attr.aria-labelledby]="'tab-' + active()">
        <kiwibi-catalog-list [part]="active()" (changed)="counts.reload()" />
      </div>
    </div>
  `,
})
export class CatalogPage {
  readonly tab = input<string>();
  private readonly router = inject(Router);
  protected readonly counts = httpResource<CatalogCounts>(() => '/api/catalog/counts');
  private readonly known = latest(this.counts);

  protected readonly tabs = computed<readonly Tab[]>(() => {
    const c = this.known();
    return [
      { code: 'measures', name: t('@catalog-measures-tab'), icon: 'bi-thermometer-half', count: c?.measures },
      { code: 'events', name: t('Événements'), icon: 'bi-lightning', count: c?.events },
      { code: 'orders', name: t('Ordres'), icon: 'bi-send', count: c?.orders },
    ];
  });
  protected readonly active = computed(() => (['measures', 'events', 'orders'].includes(this.tab() ?? '') ? this.tab() : 'measures') as CatalogPart);

  protected open(tab: string): void {
    void this.router.navigate([], { queryParams: { tab }, replaceUrl: true });
  }
}
