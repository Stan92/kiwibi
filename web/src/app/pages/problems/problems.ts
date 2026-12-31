import { httpResource } from '@angular/common/http';
import { Component, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { latest } from '../../core/latest';
import { DeviceEvent, Page } from '../../core/models';
import { refreshOnChange } from '../../core/refresh';
import { Band } from '../../shared/band';
import { EventList } from '../../shared/event-list';
import { Pager } from '../../shared/pager';

/** Ce que compte le pavé « Problèmes » du tableau de bord. */
@Component({
  imports: [Band, EventList, Pager, TranslatePipe],
  template: `
    <kiwibi-band [heading]="'Problèmes' | translate" />
    <div class="kb-content">
      @if (resource.error()) {
        <div class="kb-alert" role="alert">
          <i class="bi bi-exclamation-triangle" aria-hidden="true"></i>
          <span class="flex-grow-1">{{ "Les problèmes n'ont pas pu être lus." | translate }}</span>
          <button type="button" class="btn btn-plain" (click)="resource.reload()">{{ 'Réessayer' | translate }}</button>
        </div>
      }
      @if (list(); as page) {
        <section class="card" aria-labelledby="problems-title">
          <div class="card-header kb-head"><h2 class="h3 mb-0" id="problems-title">{{ 'Depuis 24 heures' | translate }}</h2></div>
          <p class="card-body pt-0 mb-0 text-secondary">{{ 'Appareils passés hors ligne, commandes sans succès et alertes des capteurs.' | translate }}</p>
          @if (page.total) {
            <kiwibi-events [events]="page.items" [named]="true" />
            <kiwibi-pager [label]="'problèmes' | translate" [current]="page.number" [total]="page.total" [size]="page.size" (choose)="number.set($event)" />
          } @else {
            <p class="card-body pt-0 mb-0">{{ "Aucun problème : tout s'est bien passé." | translate }}</p>
          }
        </section>
      } @else if (resource.isLoading()) {
        <p class="text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
      }
    </div>
  `,
})
export class Problems {
  protected readonly number = signal(1);
  protected readonly resource = httpResource<Page<DeviceEvent>>(() => ({
    url: '/api/events', params: { problems: true, page: this.number() },
  }));
  protected readonly list = latest(this.resource);

  constructor() {
    refreshOnChange(() => this.resource.reload());
  }
}
