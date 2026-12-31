import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { Catalog } from '../../core/catalog';
import { errorMessage } from '../../core/errors';
import { dateTime } from '../../core/format';
import { latest } from '../../core/latest';
import { Live } from '../../core/live';
import { Page } from '../../core/models';
import { reloader } from '../../core/refresh';
import { lightsOrder, sceneOrder, sceneText } from '../../core/scenarios';
import { Session } from '../../core/session';
import { Toasts } from '../../core/toasts';
import { mark, t } from '../../core/translation';
import { Trash, TrashItem, TrashKind } from '../../core/trash';
import { Band } from '../../shared/band';
import { Dialogs } from '../../shared/dialogs';
import { Pager } from '../../shared/pager';
import { PasswordDialog } from '../../shared/password-dialog';

/** Des clés : traduites dans « rows ». */
const kinds: Record<TrashKind, { name: string; icon: string }> = {
  device: { name: mark('Appareil'), icon: 'bi-cpu' },
  place: { name: mark('Lieu'), icon: 'bi-geo-alt' },
  alertRule: { name: mark("Règle d'alerte"), icon: 'bi-bell' },
  scenario: { name: mark('Scénario'), icon: 'bi-diagram-2' },
  schedule: { name: mark('Programmation'), icon: 'bi-clock' },
  scene: { name: mark('Ambiance'), icon: 'bi-magic' },
};

const day = 24 * 60 * 60 * 1000;

/** Ce qui a été supprimé, gardé un temps : on le restaure, ou on l'efface pour de bon. */
@Component({
  imports: [Band, Pager, TranslatePipe],
  template: `
    <kiwibi-band [heading]="'Corbeille' | translate" />
    <div class="kb-content">
      @if (problem(); as message) {
        <div class="kb-alert" role="alert">
          <i class="bi bi-exclamation-triangle" aria-hidden="true"></i>
          <span class="flex-grow-1">{{ message }}</span>
          <button type="button" class="btn btn-plain" (click)="items.reload()">{{ 'Réessayer' | translate }}</button>
        </div>
      }
      <section class="card" [attr.aria-label]="'Corbeille' | translate">
        <div class="card-header kb-head">
          <h2 class="h3 mb-0">{{ 'Éléments supprimés' | translate }}</h2>
          <!-- Effacer pour de bon reste au client, jamais à une assistance. -->
          @if (rows().length && session.member()) {
            <button type="button" class="btn btn-danger" (click)="empty()">
              <i class="bi bi-trash me-2" aria-hidden="true"></i>{{ 'Vider la corbeille' | translate }}
            </button>
          }
        </div>
        <p class="card-body small text-secondary mb-0 pb-0">
          {{ 'Tout ce qui est supprimé reste ici 30 jours, puis est effacé pour de bon. Un appareil revient avec son historique, et sa carte se reconnecte sans nouvelle clé.' | translate }}
        </p>
        @if (rows().length) {
          <div class="table-responsive">
            <table class="table table-striped table-hover kb-table">
              <thead>
                <tr>
                  <th scope="col">{{ 'Élément' | translate }}</th>
                  <th scope="col" class="d-none d-md-table-cell">{{ 'Supprimé' | translate }}</th>
                  <th scope="col" class="d-none d-lg-table-cell">{{ 'Effacé pour de bon' | translate }}</th>
                  <th scope="col" class="text-end"><span class="visually-hidden">{{ 'Actions' | translate }}</span></th>
                </tr>
              </thead>
              <tbody>
                @for (row of rows(); track row.kind + row.id) {
                  <tr>
                    <td>
                      <div class="d-flex align-items-start gap-2">
                        <i class="bi fs-5" [class]="row.icon" aria-hidden="true"></i>
                        <div>
                          <strong class="text-break">{{ row.title }}</strong>
                          <div class="small text-secondary text-break">{{ row.detail }}</div>
                          <div class="d-md-none small text-secondary">{{ row.deleted }}</div>
                          <div class="d-lg-none small text-secondary">{{ row.erased }}</div>
                        </div>
                      </div>
                    </td>
                    <td class="d-none d-md-table-cell">{{ row.deleted }}</td>
                    <td class="d-none d-lg-table-cell">{{ row.erased }}</td>
                    <td class="text-end">
                      <div class="d-inline-flex gap-2">
                        <button type="button" class="btn btn-plain" [disabled]="busy()" [attr.aria-label]="row.restoreLabel" (click)="restore(row.item)">
                          <i class="bi bi-arrow-counterclockwise me-1" aria-hidden="true"></i>{{ 'Restaurer' | translate }}
                        </button>
                        @if (session.member()) {
                          <button type="button" class="btn btn-danger btn-icon" [title]="'Effacer pour de bon' | translate" [attr.aria-label]="row.eraseLabel" (click)="erase(row.item, row.title)">
                            <i class="bi bi-x-lg" aria-hidden="true"></i>
                          </button>
                        }
                      </div>
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        } @else if (list()) {
          <p class="card-body text-secondary mb-0">{{ 'La corbeille est vide.' | translate }}</p>
        } @else if (!problem()) {
          <p class="card-body text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
        }
        @if (list(); as found) {
          <kiwibi-pager [label]="'éléments' | translate" [current]="found.number" [total]="found.total" [size]="found.size" (choose)="page.set($event)" />
        }
      </section>
    </div>
  `,
})
export class TrashPage {
  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly toasts = inject(Toasts);
  private readonly trash = inject(Trash);
  private readonly catalog = inject(Catalog);
  protected readonly session = inject(Session);

  protected readonly page = signal(1);
  protected readonly busy = signal(false);
  protected readonly items = httpResource<Page<TrashItem>>(() => ({ url: '/api/trash', params: { page: this.page() } }));
  protected readonly list = latest(this.items);
  private readonly reload = reloader(this.items);

  constructor() {
    const live = inject(Live);
    effect(() => {
      if (live.changes() > 0) untracked(this.reload);
    });
  }

  protected readonly rows = computed(() => {
    const words = this.catalog.words();
    const now = Date.now();
    return (this.list()?.items ?? []).map((item) => {
      const kind = kinds[item.kind];
      const title = item.kind === 'schedule' ? (item.order ? item.order === lightsOrder ? t('Lumières') : item.order === sceneOrder ? sceneText(item.name) : words.order(item.order)?.name ?? item.order : t('Programmation')) : item.name;
      const where = [item.kind === 'device' || item.kind === 'place' ? null : item.device, item.kind === 'place' ? null : item.place]
        .filter(Boolean).join(' · ');
      const days = Math.max(0, Math.ceil((new Date(item.erasedAt).getTime() - now) / day));
      return {
        item, kind: item.kind, id: item.id, icon: kind.icon, title,
        detail: where ? `${t(kind.name)} · ${where}` : t(kind.name),
        deleted: item.deletedBy
          ? t('Le {{date}}, par {{name}}', { date: dateTime(item.deletedAt), name: item.deletedBy })
          : t('Le {{date}}', { date: dateTime(item.deletedAt) }),
        erased: days <= 1 ? t('Effacé demain') : t('Effacé dans {{days}} jours', { days }),
        restoreLabel: t('Restaurer {{name}}', { name: title }),
        eraseLabel: t('Effacer {{name}} pour de bon', { name: title }),
      };
    });
  });

  protected readonly problem = computed(() => {
    const error = this.items.error();
    return error ? errorMessage(error) : null;
  });

  protected async restore(item: TrashItem): Promise<void> {
    this.busy.set(true);
    try {
      await this.trash.restore(item.kind, item.id);
      this.toasts.success(t('Restauré.'));
    } catch (error) {
      this.toasts.failure(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
    this.reload();
  }

  protected async erase(item: TrashItem, title: string): Promise<void> {
    const dialog = await this.dialogs.open(PasswordDialog, {
      heading: t('Effacer pour de bon'), label: t('Effacer'), danger: true,
      text: item.kind === 'device'
        ? t('« {{name}} » et tout son historique seront effacés, et sa carte ne pourra plus se connecter. On ne pourra plus le restaurer.', { name: title })
        : t('« {{name}} » sera effacé. On ne pourra plus le restaurer.', { name: title }),
      action: (password) => firstValueFrom(this.http.post(`/api/trash/${item.kind}/${encodeURIComponent(item.id)}/erase`, { password })),
    });
    if (dialog.done) this.changed();
  }

  protected async empty(): Promise<void> {
    const dialog = await this.dialogs.open(PasswordDialog, {
      heading: t('Vider la corbeille'), label: t('Vider'), danger: true,
      text: this.session.isSuper()
        ? t('Tout ce qui est dans la corbeille sera effacé pour de bon, avec son historique.')
        : t('Tout ce qui est dans la corbeille pour vos lieux sera effacé pour de bon, avec son historique.'),
      action: (password) => firstValueFrom(this.http.post('/api/trash/empty', { password })),
    });
    if (dialog.done) this.changed();
  }

  private changed(): void {
    this.trash.changed();
    this.reload();
  }
}
