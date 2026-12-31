import { httpResource } from '@angular/common/http';
import { Component, computed, input, linkedSignal } from '@angular/core';
import { dateTime, day, stateOf } from '@kiwibi/core/format';
import { latest } from '@kiwibi/core/latest';
import { Page } from '@kiwibi/core/models';
import { Pager } from '@kiwibi/shared/pager';
import { SearchBox } from '@kiwibi/shared/search-box';
import { DeviceRow } from '../../core/models';
import { liveRequest } from '../../core/live';
import { t } from '@kiwibi/core/translation';
import { TranslatePipe } from '@ngx-translate/core';

const when = (at: string | null, none: string): string => (at ? dateTime(at) : none);

/** « ESP32-C6 rév. 0.2 », « 1 cœur · flash 8 Mo », « ESP-IDF v6.1.1 », « compilé le 28 déc. 2026 ». Ce qui n'est pas su est omis. */
function hardwareLines(hardware: DeviceRow['hardware']): string[] {
  if (!hardware) return [];
  const { chip, revision, cores, flashMb, idf, built } = hardware;
  return [
    [chip && (revision ? t('{{chip}} rév. {{revision}}', { chip, revision }) : chip)],
    [
      cores && (cores === 1 ? t('1 cœur') : t('{{count}} cœurs', { count: cores })),
      flashMb && t('flash {{size}} Mo', { size: flashMb }),
    ],
    [idf && `ESP-IDF ${idf}`],
    [built && t('compilé le {{date}}', { date: day(built) })],
  ].map((line) => line.filter(Boolean).join(' · ')).filter(Boolean);
}

/** « SONOFF SNZB-04P × 3 ». */
const sensorText = ({ maker, model, count }: DeviceRow['sensors'][number]): string =>
  [maker, model].filter(Boolean).join(' ') + (count > 1 ? ` × ${count}` : '');

/** Les appareils d'un compte, sans leur nom ni ce qu'ils mesurent. */
@Component({
  selector: 'kiwibi-devices-tab',
  imports: [Pager, SearchBox, TranslatePipe],
  template: `
    <section class="card" [attr.aria-label]="'Appareils' | translate">
      <div class="card-body kb-filters"><kiwibi-search [hint]="'Identifiant, modèle ou fabricant' | translate" [value]="filter()" (search)="search.set($event)" /></div>
      @if (list(); as found) {
        @if (rows().length) {
          <div class="table-responsive">
            <table class="table table-striped kb-table">
              <thead>
                <tr>
                  <th scope="col">{{ 'Identifiant' | translate }}</th>
                  <th scope="col">{{ 'État' | translate }}</th>
                  <th scope="col">{{ 'Modèle' | translate }}</th>
                  <th scope="col">{{ 'Catégorie' | translate }}</th>
                  <th scope="col">{{ 'Versions' | translate }}</th>
                  <th scope="col">{{ 'Matériel' | translate }}</th>
                  <th scope="col">{{ 'Capteurs' | translate }}</th>
                  <th scope="col">{{ 'Lieu' | translate }}</th>
                  <th scope="col">{{ 'Première connexion' | translate }}</th>
                  <th scope="col">{{ 'Dernière connexion' | translate }}</th>
                </tr>
              </thead>
              <tbody>
                @for (d of rows(); track d.id) {
                  <tr>
                    <td><span class="kb-code text-break">{{ d.id }}</span></td>
                    <td [attr.data-label]="'État' | translate">
                      <span class="kb-state" [class.off]="!d.online">{{ d.state }}</span>
                      @if (d.offline; as cause) {
                        <div class="small text-secondary" [title]="cause.explanation">{{ cause.name }}</div>
                        @if (cause.refused) {
                          <div class="small text-secondary">{{ cause.refused === 1 ? ('1 connexion refusée' | translate) : ('{{count}} connexions refusées' | translate: { count: cause.refused }) }}</div>
                        }
                      }
                    </td>
                    <td class="text-break" [attr.data-label]="'Modèle' | translate">{{ d.modelText }}</td>
                    <td [attr.data-label]="'Catégorie' | translate">{{ d.category ?? '—' }}</td>
                    <td class="text-nowrap" [attr.data-label]="'Versions' | translate">
                      @for (version of d.versions; track version) { <div>{{ version }}</div> } @empty { — }
                    </td>
                    <td class="text-nowrap" [attr.data-label]="'Matériel' | translate">
                      @for (line of d.hardwareText; track $index) { <div [class.small]="$index" [class.text-secondary]="$index">{{ line }}</div> } @empty { — }
                    </td>
                    <td class="text-nowrap" [attr.data-label]="'Capteurs' | translate">
                      @for (sensor of d.sensorTexts; track sensor) { <div>{{ sensor }}</div> } @empty { — }
                    </td>
                    <td class="text-nowrap" [attr.data-label]="'Lieu' | translate">{{ 'Lieu {{number}}' | translate: { number: d.place } }}</td>
                    <td class="text-nowrap" [attr.data-label]="'Première connexion' | translate">{{ d.first }}</td>
                    <td class="text-nowrap" [attr.data-label]="'Dernière connexion' | translate">{{ d.last }}</td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        } @else {
          <p class="card-body text-secondary mb-0">{{ search() ? ('Aucun appareil ne correspond.' | translate) : ('Aucun appareil.' | translate) }}</p>
        }
        <kiwibi-pager [label]="'appareils' | translate" [current]="found.number" [total]="found.total" [size]="found.size" (choose)="page.set($event)" />
      } @else {
        <p class="card-body text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
      }
    </section>
  `,
})
export class DevicesTab {
  readonly accountId = input.required<string>();
  /** Le filtre de départ (`?q=`), venu de la recherche globale. */
  readonly filter = input('');
  protected readonly search = linkedSignal(() => this.filter());
  protected readonly page = linkedSignal({ source: this.search, computation: () => 1 });
  protected readonly list = latest(
    httpResource<Page<DeviceRow>>(liveRequest(() => ({
      url: `/api/accounts/${this.accountId()}/devices`,
      params: { page: this.page(), ...(this.search() && { search: this.search() }) },
    }), () => this.accountId())),
    () => this.accountId(),
  );
  protected readonly rows = computed(() => (this.list()?.items ?? []).map((x) => ({
    ...x,
    state: stateOf(x),
    modelText: [x.model, x.maker].filter(Boolean).join(' · ') || t('Non décrit'),
    versions: [x.version && t('application {{version}}', { version: x.version }), x.sdk && `SDK ${x.sdk}`].filter(Boolean),
    hardwareText: hardwareLines(x.hardware),
    sensorTexts: x.sensors.map(sensorText),
    first: when(x.firstSeenAt, t('Inconnue')),
    last: when(x.lastSeenAt, t('Jamais')),
  })));
}
