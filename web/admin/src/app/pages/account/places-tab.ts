import { httpResource } from '@angular/common/http';
import { Component, computed, input, signal } from '@angular/core';
import { latest } from '@kiwibi/core/latest';
import { Page } from '@kiwibi/core/models';
import { RouterLink } from '@angular/router';
import { Pager } from '@kiwibi/shared/pager';
import { PlaceRow } from '../../core/models';
import { liveRequest } from '../../core/live';
import { TranslatePipe } from '@ngx-translate/core';

const position = (latitude: number | null, longitude: number | null): string | null =>
  latitude === null || longitude === null ? null : `${latitude.toFixed(5)}, ${longitude.toFixed(5)}`;

/** Les lieux d'un compte, désignés par leur numéro : leur nom reste au client. */
@Component({
  selector: 'kiwibi-places-tab',
  imports: [Pager, RouterLink, TranslatePipe],
  template: `
    <section class="card" [attr.aria-label]="'Lieux' | translate">
      @if (list(); as found) {
        @if (rows().length) {
          <div class="table-responsive">
            <table class="table table-striped kb-table">
              <thead><tr><th scope="col">{{ 'Lieu' | translate }}</th><th scope="col">{{ 'Position' | translate }}</th><th scope="col">{{ 'Appareils' | translate }}</th></tr></thead>
              <tbody>
                @for (p of rows(); track p.number) {
                  <tr>
                    <td><strong>{{ 'Lieu {{number}}' | translate: { number: p.number } }}</strong></td>
                    <td [attr.data-label]="'Position' | translate">
                      @if (p.position; as at) {
                        <span class="kb-code">{{ at }}</span>
                        <a
                          class="ms-2 text-nowrap" routerLink="/map" [queryParams]="{ account: accountId(), place: p.number }"
                          [attr.aria-label]="'Voir sur la carte : lieu {{number}}' | translate: { number: p.number }"
                        >
                          <i class="bi bi-map" aria-hidden="true"></i> {{ 'Voir sur la carte' | translate }}
                        </a>
                      } @else {
                        <span class="text-secondary">{{ 'Inconnue' | translate }}</span>
                      }
                    </td>
                    <td [attr.data-label]="'Appareils' | translate">{{ p.devices }}</td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        } @else {
          <p class="card-body text-secondary mb-0">{{ 'Aucun lieu.' | translate }}</p>
        }
        <kiwibi-pager [label]="'lieux' | translate" [current]="found.number" [total]="found.total" [size]="found.size" (choose)="page.set($event)" />
      } @else {
        <p class="card-body text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
      }
    </section>
  `,
})
export class PlacesTab {
  readonly accountId = input.required<string>();
  protected readonly page = signal(1);
  protected readonly list = latest(
    httpResource<Page<PlaceRow>>(liveRequest(() => ({
      url: `/api/accounts/${this.accountId()}/places`, params: { page: this.page() },
    }), () => this.accountId())),
    () => this.accountId(),
  );
  protected readonly rows = computed(() => (this.list()?.items ?? []).map((p) => ({ ...p, position: position(p.latitude, p.longitude) })));
}
