import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, inject, input, linkedSignal, output, signal } from '@angular/core';
import { errorMessage } from '@kiwibi/core/errors';
import { latest } from '@kiwibi/core/latest';
import { Page } from '@kiwibi/core/models';
import { Toasts } from '@kiwibi/core/toasts';
import { Dialogs } from '@kiwibi/shared/dialogs';
import { Pager } from '@kiwibi/shared/pager';
import { SearchBox } from '@kiwibi/shared/search-box';
import { firstValueFrom } from 'rxjs';
import { mark, t } from '@kiwibi/core/translation';
import { TranslatePipe } from '@ngx-translate/core';
import { OrderRow, SignalRow, describeUses } from '../../core/models';
import { OrderDialog } from './order-dialog';
import { SignalDialog } from './signal-dialog';

export type CatalogPart = 'measures' | 'events' | 'orders';

const names: Record<CatalogPart, { label: string; list: string; add: string; empty: string }> = {
  measures: { label: mark('mesures'), list: mark('Liste des mesures'), add: mark('Ajouter une mesure'), empty: mark('Aucune mesure ne correspond.') },
  events: { label: mark('événements'), list: mark('Liste des événements'), add: mark('Ajouter un événement'), empty: mark('Aucun événement ne correspond.') },
  orders: { label: mark('ordres'), list: mark('Liste des ordres'), add: mark('Ajouter un ordre'), empty: mark('Aucun ordre ne correspond.') },
};

const texts = {
  edit: (code: string) => t('Modifier {{name}}', { name: code }),
  remove: (code: string) => t('Retirer {{name}}', { name: code }),
};

interface Line {
  code: string;
  name: string;
  english: string | null;
  details: string;
  uses: string;
  internal: boolean;
  row: SignalRow | OrderRow;
}

/** Une partie du catalogue : recherche, liste paginée, ajout, modification, retrait. */
@Component({
  selector: 'kiwibi-catalog-list',
  imports: [Pager, SearchBox, TranslatePipe],
  template: `
    <section class="card" [attr.aria-label]="names().list | translate">
      <div class="card-body kb-filters">
        <kiwibi-search [hint]="'Code ou nom' | translate" (search)="search.set($event)" />
        <button type="button" class="btn btn-primary ms-auto" (click)="edit(null)">
          <i class="bi bi-plus-lg" aria-hidden="true"></i> {{ names().add | translate }}
        </button>
      </div>
      @if (problem(); as message) {
        <div class="kb-alert mx-3" role="alert"><i class="bi bi-exclamation-triangle" aria-hidden="true"></i>{{ message }}</div>
      }
      @if (list(); as found) {
        @if (lines().length) {
          <div class="table-responsive">
            <table class="table table-striped kb-table">
              <thead>
                <tr><th scope="col">{{ 'Code' | translate }}</th><th scope="col">{{ 'Nom' | translate }}</th><th scope="col">{{ 'Détails' | translate }}</th><th scope="col">{{ 'Usages' | translate }}</th><th scope="col"><span class="visually-hidden">{{ 'Actions' | translate }}</span></th></tr>
              </thead>
              <tbody>
                @for (l of lines(); track l.code) {
                  <tr>
                    <td><span class="kb-code text-break">{{ l.code }}</span></td>
                    <td [attr.data-label]="'Nom' | translate">{{ l.name }}@if (l.english) {<div class="small text-secondary" lang="en">{{ l.english }}</div>}</td>
                    <td class="small" [attr.data-label]="'Détails' | translate">{{ l.details }}</td>
                    <td class="small" [attr.data-label]="'Usages' | translate">@if (l.uses) {{{ l.uses }}} @else {{{ 'Aucun' | translate }}}</td>
                    <td class="text-end text-nowrap">
                      @if (l.internal) {
                        <span class="small text-secondary">{{ 'Envoyé par Kiwibi lui-même' | translate }}</span>
                      } @else {
                        <button type="button" class="btn btn-plain btn-sm" [attr.aria-label]="texts.edit(l.code)" (click)="edit(l.row)">{{ 'Modifier' | translate }}</button>
                        <button type="button" class="btn btn-plain btn-sm text-danger" [attr.aria-label]="texts.remove(l.code)" (click)="remove(l)">{{ 'Retirer' | translate }}</button>
                      }
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        } @else {
          <p class="card-body text-secondary mb-0">{{ names().empty | translate }}</p>
        }
        <kiwibi-pager [label]="names().label | translate" [current]="found.number" [total]="found.total" [size]="found.size" (choose)="page.set($event)" />
      } @else if (!problem()) {
        <p class="card-body text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
      }
    </section>
  `,
})
export class CatalogList {
  readonly part = input.required<CatalogPart>();
  /** Après un ajout ou un retrait : les nombres des onglets changent. */
  readonly changed = output<void>();

  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly toasts = inject(Toasts);
  protected readonly texts = texts;
  protected readonly names = computed(() => names[this.part()]);
  protected readonly search = signal('');
  protected readonly page = linkedSignal({ source: () => [this.part(), this.search()], computation: () => 1 });
  private readonly resource = httpResource<Page<SignalRow | OrderRow>>(() => ({
    url: `/api/catalog/${this.part()}`, params: { search: this.search(), page: this.page() },
  }));
  protected readonly list = latest(this.resource, () => this.part());
  protected readonly problem = computed(() => { const error = this.resource.error(); return error ? errorMessage(error) : null; });

  protected readonly lines = computed<Line[]>(() => (this.list()?.items ?? []).map((row) => {
    if ('order' in row) {
      const o = row.order;
      const count = o.parameters.length;
      const params = count > 1 ? t('{{count}} paramètres', { count }) : count ? t('1 paramètre') : t('Sans paramètre');
      const details = [o.group, params, o.warning ? t('avec avertissement') : null];
      return { code: o.code, name: o.name, english: row.english.name, details: details.filter(Boolean).join(' · '), uses: describeUses(row.uses), internal: !!o.internal, row };
    }
    const s = row.signal;
    const limits = s.min !== null || s.max !== null ? t('de {{min}} à {{max}}', { min: s.min ?? '…', max: s.max ?? '…' }) : null;
    const decimals = s.decimals > 1 ? t('{{count}} décimales', { count: s.decimals }) : s.decimals ? t('1 décimale') : t('0 décimale');
    const details = s.kind === 'measure'
      ? [s.unit || t('sans unité'), decimals, limits]
      : [s.alert ? t('Signalé comme un problème') : null];
    return { code: s.code, name: s.name, english: row.english, details: details.filter(Boolean).join(' · '), uses: describeUses(row.uses), internal: false, row };
  }));

  protected async edit(row: SignalRow | OrderRow | null): Promise<void> {
    const part = this.part();
    const window = part === 'orders'
      ? await this.dialogs.open(OrderDialog, { row: row as OrderRow | null }, true)
      : await this.dialogs.open(SignalDialog, { row: row as SignalRow | null, kind: part === 'measures' ? 'measure' : 'event' });
    if (!window.done) return;
    this.toasts.success(row ? t('Modification enregistrée.') : t('Ajouté au catalogue.'));
    this.resource.reload();
    if (!row) this.changed.emit();
  }

  protected async remove(line: Line): Promise<void> {
    const text = t('Le code {{code}} ne sera plus reconnu par Kiwibi.', { code: line.code });
    const removed = await this.dialogs.confirm(t('Retirer « {{name}} »', { name: line.name }),
      line.uses ? `${text} ${t('Il sert encore : {{uses}}.', { uses: line.uses })}` : text, t('Retirer'),
      () => firstValueFrom(this.http.delete(`/api/catalog/${this.part()}/${line.code}`)));
    if (!removed) return;
    this.toasts.success(t('Retiré du catalogue.'));
    this.resource.reload();
    this.changed.emit();
  }
}
