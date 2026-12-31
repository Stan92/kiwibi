import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { announcementKinds } from '@kiwibi/core/announcements';
import { errorMessage } from '@kiwibi/core/errors';
import { dateTime } from '@kiwibi/core/format';
import { latest } from '@kiwibi/core/latest';
import { Page } from '@kiwibi/core/models';
import { Toasts } from '@kiwibi/core/toasts';
import { Band } from '@kiwibi/shared/band';
import { Dialogs } from '@kiwibi/shared/dialogs';
import { Pager } from '@kiwibi/shared/pager';
import { firstValueFrom } from 'rxjs';
import { mark, t } from '@kiwibi/core/translation';
import { TranslatePipe } from '@ngx-translate/core';
import { AnnouncementRow, AnnouncementState } from '../../core/models';
import { AnnouncementDialog } from './announcement-dialog';

const states: Record<AnnouncementState, { name: string; css: string }> = {
  coming: { name: mark('À venir'), css: 'text-bg-primary' },
  current: { name: mark('En cours'), css: 'text-bg-success' },
  ended: { name: mark('Terminée'), css: 'text-bg-secondary' },
};

/** Ce que l'équipe annonce à tous les clients : un bandeau en haut de chaque page de Kiwibi. */
@Component({
  imports: [Band, Pager, TranslatePipe],
  template: `
    <kiwibi-band [heading]="'Annonces' | translate" [home]="'Administration' | translate" />
    <div class="kb-content">
      <div class="d-flex flex-wrap align-items-center gap-3 mb-3">
        <p class="text-secondary mb-0 flex-grow-1">
          {{ 'Un bandeau en haut de toutes les pages de Kiwibi, connexion comprise, entre le début et la fin. Il apparaît aussitôt sur les pages ouvertes. Une seule annonce à la fois.' | translate }}
        </p>
        <button type="button" class="btn btn-primary" (click)="edit(null)">
          <i class="bi bi-plus-lg" aria-hidden="true"></i> {{ 'Nouvelle annonce' | translate }}
        </button>
      </div>
      <section class="card" [attr.aria-label]="'Liste des annonces' | translate">
        @if (problem(); as message) {
          <div class="kb-alert m-3" role="alert"><i class="bi bi-exclamation-triangle" aria-hidden="true"></i>{{ message }}</div>
        }
        @if (list(); as found) {
          @if (found.items.length) {
            <div class="table-responsive">
              <table class="table table-striped kb-table">
                <thead>
                  <tr><th scope="col">{{ 'Sorte' | translate }}</th><th scope="col">{{ 'Texte' | translate }}</th><th scope="col">{{ 'Période' | translate }}</th><th scope="col">{{ 'État' | translate }}</th><th scope="col"><span class="visually-hidden">{{ 'Actions' | translate }}</span></th></tr>
                </thead>
                <tbody>
                  @for (r of found.items; track r.announcement.id) {
                    @let a = r.announcement;
                    <tr>
                      <td class="text-nowrap"><i class="bi me-2" [class]="kinds[a.kind].icon" aria-hidden="true"></i>{{ kinds[a.kind].name | translate }}</td>
                      <td [attr.data-label]="'Texte' | translate" class="text-break">{{ a.text }}</td>
                      <td [attr.data-label]="'Période' | translate" class="small">{{ 'du' | translate }} <span class="text-nowrap">{{ dateTime(a.startsAt) }}</span><br />{{ 'au' | translate }} <span class="text-nowrap">{{ dateTime(a.endsAt) }}</span></td>
                      <td [attr.data-label]="'État' | translate"><span class="badge" [class]="states[r.state].css">{{ states[r.state].name | translate }}</span></td>
                      <td class="text-end text-nowrap">
                        @if (r.state !== 'ended') {
                          <button type="button" class="btn btn-plain btn-sm" (click)="edit(r)">{{ 'Modifier' | translate }}</button>
                          <button type="button" class="btn btn-plain btn-sm text-danger" (click)="end(r)">{{ 'Terminer' | translate }}</button>
                        }
                      </td>
                    </tr>
                  }
                </tbody>
              </table>
            </div>
          } @else {
            <p class="card-body text-secondary mb-0">{{ 'Aucune annonce pour l’instant.' | translate }}</p>
          }
          <kiwibi-pager [label]="'annonces' | translate" [current]="found.number" [total]="found.total" [size]="found.size" (choose)="page.set($event)" />
        } @else if (!problem()) {
          <p class="card-body text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
        }
      </section>
    </div>
  `,
})
export class AnnouncementsPage {
  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly toasts = inject(Toasts);
  protected readonly kinds = announcementKinds;
  protected readonly states = states;
  protected readonly dateTime = dateTime;
  protected readonly page = signal(1);
  private readonly resource = httpResource<Page<AnnouncementRow>>(() => ({ url: '/api/announcements', params: { page: this.page() } }));
  protected readonly list = latest(this.resource);
  protected readonly problem = computed(() => { const error = this.resource.error(); return error ? errorMessage(error) : null; });

  protected async edit(row: AnnouncementRow | null): Promise<void> {
    const window = await this.dialogs.open(AnnouncementDialog, { row });
    if (!window.done) return;
    this.toasts.success(row ? t('Annonce modifiée.') : t('Annonce publiée.'));
    this.resource.reload();
  }

  protected async end(row: AnnouncementRow): Promise<void> {
    const ended = await this.dialogs.confirm(t('Terminer l’annonce'),
      t('Elle disparaît tout de suite des pages de Kiwibi. Elle reste dans cette liste.'), t('Terminer'),
      () => firstValueFrom(this.http.post(`/api/announcements/${row.announcement.id}/end`, null)));
    if (!ended) return;
    this.toasts.success(t('Annonce terminée.'));
    this.resource.reload();
  }
}
