import { httpResource } from '@angular/common/http';
import { Component, computed, inject, input, linkedSignal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { Fault, byDay, faultKinds } from '../../core/faults';
import { periodOf } from '../../core/format';
import { latest } from '../../core/latest';
import { dateFormat } from '../../core/locale';
import { Device, Page } from '../../core/models';
import { Park } from '../../core/park';
import { refreshOnChange, reloader } from '../../core/refresh';
import { Session } from '../../core/session';
import { Toasts } from '../../core/toasts';
import { t } from '../../core/translation';
import { Dialogs } from '../../shared/dialogs';
import { Pager } from '../../shared/pager';
import { HistoryChoice, HistoryFilter, everything } from '../devices/history-filter';
import { FaultExport } from './fault-export';
import { FaultList } from './fault-list';

const longDay = dateFormat({ weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' });

/** Le journal des pannes : ce qui dure, puis l'historique jour par jour. Sur la fiche d'un appareil, seulement les siennes. */
@Component({
  selector: 'kiwibi-fault-log',
  imports: [FaultList, HistoryFilter, Pager, TranslatePipe],
  host: { class: 'kb-fault-log' },
  template: `
    @if (resource.error()) {
      <div class="kb-alert" role="alert">
        <i class="bi bi-exclamation-triangle" aria-hidden="true"></i>
        <span class="flex-grow-1">{{ "Le journal des pannes n'a pas pu être lu." | translate }}</span>
        <button type="button" class="btn btn-plain" (click)="reload()">{{ 'Réessayer' | translate }}</button>
      </div>
    }
    @if (log(); as shown) {
      <section [class.card]="!device()" aria-labelledby="faults-now">
        <div class="card-header kb-head">
          <h2 class="h3 mb-0" id="faults-now">{{ 'En ce moment' | translate }}</h2>
          @if (shown.open.length) { <span class="kb-fault-count">{{ shown.open.length }}</span> }
        </div>
        @if (shown.open.length) {
          <kiwibi-fault-list [faults]="shown.open" [named]="!device()" />
        } @else {
          <p class="kb-fault-fine"><i class="bi bi-check-circle-fill" aria-hidden="true"></i>{{ fine() }}</p>
        }
      </section>
      <section [class.card]="!device()" aria-labelledby="faults-before">
        <div class="card-header kb-head">
          <h2 class="h3 mb-0" id="faults-before">{{ 'Terminées' | translate }}</h2>
          @if (!session.assistance()) {
            <button type="button" class="btn btn-plain" (click)="save()"><i class="bi bi-download me-2" aria-hidden="true"></i>{{ 'Exporter' | translate }}</button>
          }
        </div>
        <kiwibi-history-filter prefix="faults" [label]="'Sorte de panne' | translate" [all]="'Toutes les pannes' | translate" [kinds]="kinds()" [(choice)]="choice">
          @if (!device()) {
            @if ((park.places()?.length ?? 0) > 1) {
              <div>
                <label class="form-label small" for="faults-place">{{ 'Lieu' | translate }}</label>
                <select #place class="form-select" id="faults-place" (change)="at(place.value)">
                  <option value="" [selected]="!choice().place">{{ 'Tous les lieux' | translate }}</option>
                  @for (one of park.places(); track one.id) { <option [value]="one.id" [selected]="one.id === choice().place">{{ one.name }}</option> }
                </select>
              </div>
            }
            <div>
              <label class="form-label small" for="faults-device">{{ 'Appareil' | translate }}</label>
              <select #which class="form-select" id="faults-device" (change)="of(which.value)">
                <option value="" [selected]="!choice().device">{{ 'Tous les appareils' | translate }}</option>
                @for (one of devices(); track one.id) { <option [value]="one.id" [selected]="one.id === choice().device">{{ one.name }}</option> }
              </select>
            </div>
          }
        </kiwibi-history-filter>
        @for (one of days(); track one.day) {
          <h3 class="kb-fault-day">{{ one.name }}</h3>
          <kiwibi-fault-list [faults]="one.faults" [named]="!device()" [timeOnly]="true" />
        } @empty {
          <p class="card-body text-secondary mb-0">{{ filtered() ? ('Aucune panne ne correspond à ces filtres.' | translate) : ('Aucune panne terminée.' | translate) }}</p>
        }
        @if (shown.history.total) {
          <kiwibi-pager [label]="'pannes' | translate" [current]="shown.history.number" [total]="shown.history.total" [size]="shown.history.size" (choose)="number.set($event)" />
        }
      </section>
    } @else if (resource.isLoading()) {
      <p class="text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
    }
  `,
})
export class FaultLog {
  /** Seulement les pannes de cet appareil. */
  readonly device = input<string>();

  private readonly dialogs = inject(Dialogs);
  private readonly toasts = inject(Toasts);
  protected readonly park = inject(Park);
  protected readonly session = inject(Session);

  protected readonly choice = linkedSignal<string | undefined, HistoryChoice>({ source: this.device, computation: () => everything });
  /** Un autre filtre ramène à la première page. */
  protected readonly number = linkedSignal({ source: this.choice, computation: () => 1 });
  protected readonly filtered = computed(() => Object.values(this.choice()).some(Boolean));
  protected readonly kinds = computed(() => faultKinds.map(({ code, name }) => ({ code, name: t(name) })));

  private readonly all = latest(httpResource<Device[]>(() => (this.device() ? undefined : '/api/map/devices')));
  protected readonly devices = computed(() => {
    const place = this.choice().place;
    return (this.all() ?? []).filter((d) => !place || d.placeId === place).sort((a, b) => a.name.localeCompare(b.name));
  });

  protected readonly resource = httpResource<{ open: Fault[]; history: Page<Fault> }>(() => {
    const { kind, from, to, place } = this.choice();
    const device = this.device() ?? this.choice().device;
    return { url: '/api/faults', params: { page: this.number(), ...(kind && { kind }), ...(place && { place }), ...(device && { device }), ...periodOf(from, to) } };
  });
  protected readonly log = latest(this.resource, this.device);
  protected readonly reload = reloader(this.resource);
  protected readonly days = computed(() => byDay(this.log()?.history.items ?? []).map((one) => ({ ...one, name: longDay().format(new Date(one.day)) })));
  protected readonly fine = computed(() =>
    this.device() ? t('Cet appareil fonctionne.') : this.filtered() ? t('Aucune panne en cours pour ces filtres.') : t('Tout le matériel fonctionne.'));

  constructor() {
    refreshOnChange(this.reload);
  }

  protected at(place: string): void {
    this.choice.update((choice) => ({ ...choice, place, device: '' }));
  }

  protected of(device: string): void {
    this.choice.update((choice) => ({ ...choice, device }));
  }

  protected async save(): Promise<void> {
    const dialog = await this.dialogs.open(FaultExport, { choice: { ...this.choice(), device: this.device() ?? this.choice().device } });
    if (dialog.done) this.toasts.success(t('Le fichier est dans vos téléchargements.'));
  }
}
