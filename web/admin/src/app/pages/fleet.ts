import { httpResource } from '@angular/common/http';
import { Component, computed } from '@angular/core';
import { errorMessage } from '@kiwibi/core/errors';
import { FleetThresholds } from '@kiwibi/core/fleet';
import { latest } from '@kiwibi/core/latest';
import { locale } from '@kiwibi/core/locale';
import { t } from '@kiwibi/core/translation';
import { Band } from '@kiwibi/shared/band';
import { TranslatePipe } from '@ngx-translate/core';
import { liveRequest } from '../core/live';

interface FleetRow {
  model: string | null;
  version: string | null;
  sdk: string | null;
  devices: number;
  accounts: number;
  online: number;
  cutsPerCardPerDay: number;
  cutsMore: boolean;
  previous: string | null;
  crashes: number;
}

interface FleetHealth {
  thresholds: FleetThresholds;
  rows: FleetRow[];
}

/** L'état du parc par modèle et version, tous comptes confondus, Ses seuils se règlent dans « Paramètres ». */
@Component({
  imports: [Band, TranslatePipe],
  template: `
    <kiwibi-band [heading]="'État du parc' | translate" [home]="'Administration' | translate" />
    <div class="kb-content">
      @if (problem(); as message) {
        <div class="kb-alert" role="alert">
          <i class="bi bi-exclamation-triangle" aria-hidden="true"></i><span class="flex-grow-1">{{ message }}</span>
          <button type="button" class="btn btn-plain" (click)="resource.reload()">{{ 'Réessayer' | translate }}</button>
        </div>
      }
      <section class="card" aria-labelledby="fleet-versions">
        <div class="card-header kb-head"><h2 class="h3 mb-0" id="fleet-versions">{{ 'Par modèle et version' | translate }}</h2></div>
        <p class="card-body pt-0 mb-0 small text-secondary">
          {{ "Cartes reliées et déjà vues, tous comptes confondus. Coupures : passages hors ligne par carte et par jour, sur 7 jours. Plantages : redémarrages subis sur 7 jours (plantage, programme bloqué, tension trop basse), cartes en SDK 0.9.0 ou plus. Une version est signalée si elle se coupe au moins deux fois plus que la précédente du même modèle, avec au moins 5 cartes de chaque côté." | translate }}
        </p>
        @if (rows().length) {
          <div class="table-responsive">
            <table class="table table-striped kb-table mb-0">
              <thead>
                <tr>
                  <th scope="col">{{ 'Modèle' | translate }}</th><th scope="col">{{ 'Version' | translate }}</th><th scope="col">SDK</th>
                  <th scope="col">{{ 'Cartes' | translate }}</th><th scope="col">{{ 'En ligne' | translate }}</th>
                  <th scope="col">{{ 'Coupures' | translate }}</th><th scope="col">{{ 'Plantages' | translate }}</th>
                </tr>
              </thead>
              <tbody>
                @for (r of rows(); track $index) {
                  <tr [class.table-danger]="r.cutsMore">
                    <td>@if (r.known) {<span class="kb-code">{{ r.model }}</span>} @else {<span class="text-secondary">{{ r.model }}</span>}</td>
                    <td [attr.data-label]="'Version' | translate">{{ r.version }}</td>
                    <td data-label="SDK">{{ r.sdk }}</td>
                    <td [attr.data-label]="'Cartes' | translate">{{ r.cards }}</td>
                    <td [attr.data-label]="'En ligne' | translate">{{ r.online }}</td>
                    <td [attr.data-label]="'Coupures' | translate">
                      {{ r.cuts }}
                      @if (r.warning) { <div class="small text-danger fw-semibold">{{ r.warning }}</div> }
                    </td>
                    <td [attr.data-label]="'Plantages' | translate">{{ r.crashes }}</td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        } @else if (fleet()) {
          <p class="card-body pt-0 mb-0">{{ 'Aucune carte reliée pour le moment.' | translate }}</p>
        } @else {
          <p class="card-body pt-0 mb-0 text-secondary">{{ 'Chargement…' | translate }}</p>
        }
      </section>

    </div>
  `,
})
export class FleetPage {
  protected readonly resource = httpResource<FleetHealth>(liveRequest(() => '/api/fleet'));
  protected readonly fleet = latest(this.resource);
  protected readonly problem = computed(() => (this.resource.error() ? errorMessage(this.resource.error()) : null));

  protected readonly rows = computed(() => {
    const number = (value: number) => value.toLocaleString(locale(), { maximumFractionDigits: 2 });
    return (this.fleet()?.rows ?? []).map((r) => ({
      model: r.model ?? t('(sans modèle)'),
      known: r.model !== null,
      version: r.version ?? '–',
      sdk: r.sdk ?? '–',
      cards: r.accounts > 1
        ? t('{{cards}} ({{accounts}} comptes)', { cards: r.devices, accounts: r.accounts })
        : t('{{cards}} ({{accounts}} compte)', { cards: r.devices, accounts: r.accounts }),
      online: `${r.online} / ${r.devices}`,
      cuts: t('{{count}} par carte et par jour', { count: number(r.cutsPerCardPerDay) }),
      cutsMore: r.cutsMore,
      warning: r.cutsMore ? t('Se coupe plus que la {{previous}}', { previous: r.previous }) : null,
      crashes: r.crashes,
    }));
  });
}
