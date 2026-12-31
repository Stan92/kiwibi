import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { Clock } from '../../core/clock';
import { errorMessage } from '../../core/errors';
import { ago } from '../../core/format';
import { latest } from '../../core/latest';
import { Live } from '../../core/live';
import { Park } from '../../core/park';
import { reloader } from '../../core/refresh';
import { Toasts } from '../../core/toasts';
import { t } from '../../core/translation';
import { WallLink, WallScreen, isCommand } from '../../core/walls';
import { Band } from '../../shared/band';
import { Dialogs } from '../../shared/dialogs';
import { MenuAction, MoreMenu } from '../../shared/more-menu';
import { WallLinkDialog } from './wall-link-dialog';

/** Au plus, comme le serveur. */
const MAX_WALLS = 20;

/** Les écrans muraux : une tablette au mur, reliée par un code, qui ne voit que ce que montrent ses widgets. */
@Component({
  imports: [Band, MoreMenu, RouterLink, TranslatePipe],
  template: `
    <kiwibi-band [heading]="'Écrans muraux' | translate" />
    <div class="kb-content">
      <div class="d-flex flex-wrap align-items-start gap-3 mb-3">
        <p class="text-secondary mb-0 flex-grow-1 kb-walls-lead">
          {{ "Une tablette au mur montre en grand les widgets choisis : l'heure, la météo, des mesures, une courbe, une photo, des boutons. Elle a son propre accès : rien d'autre du compte n'est ouvert depuis elle. 20 écrans au plus." | translate }}
        </p>
        @if (full()) {
          <button type="button" class="btn btn-primary" disabled>
            <i class="bi bi-plus-lg me-2" aria-hidden="true"></i>{{ 'Ajouter un écran mural' | translate }}
          </button>
        } @else {
          <a class="btn btn-primary" routerLink="/walls/new">
            <i class="bi bi-plus-lg me-2" aria-hidden="true"></i>{{ 'Ajouter un écran mural' | translate }}
          </a>
        }
      </div>
      @if (problem(); as message) {
        <div class="kb-alert mb-3" role="alert">
          <i class="bi bi-exclamation-triangle" aria-hidden="true"></i><span class="flex-grow-1">{{ message }}</span>
          <button type="button" class="btn btn-plain" (click)="walls.reload()">{{ 'Réessayer' | translate }}</button>
        </div>
      }
      @if (rows().length) {
        <ul class="kb-walls list-unstyled mb-0">
          @for (row of rows(); track row.wall.id) {
            <li class="card kb-wall-card kb-openable" [attr.aria-label]="row.wall.name">
              <div class="kb-wall-card-top">
                <i class="bi bi-tablet-landscape" aria-hidden="true"></i>
                <a class="kb-wall-card-name kb-open text-break" [routerLink]="['/walls', row.wall.id]">{{ row.wall.name }}</a>
                <span class="badge" [class]="row.wall.linked ? 'text-bg-success' : 'text-bg-secondary'">{{ row.state }}</span>
              </div>
              <div class="kb-wall-mini" aria-hidden="true">
                @for (widget of row.wall.widgets; track $index) {
                  <span [class]="'kb-size-' + widget.size"></span>
                }
              </div>
              <div class="small text-secondary">
                <div>{{ row.where }}</div>
                <div>{{ row.options }}</div>
                <div>{{ row.seen }}</div>
              </div>
              <div class="d-flex flex-wrap gap-2 mt-auto">
                <button type="button" class="btn btn-plain" [disabled]="busy()" [attr.aria-label]="row.labels.link" (click)="link(row.wall)">
                  <i class="bi bi-qr-code me-1" aria-hidden="true"></i>{{ 'Relier une tablette' | translate }}
                </button>
                <kiwibi-more class="ms-auto" [label]="row.labels.more" [actions]="actionsFor(row.wall, row.labels)" />
              </div>
            </li>
          }
        </ul>
      } @else if (list()) {
        <div class="card card-body text-center text-secondary">
          <i class="bi bi-tablet-landscape fs-1" aria-hidden="true"></i>
          <p class="mb-0">{{ 'Aucun écran mural pour le moment.' | translate }}</p>
        </div>
      } @else if (!problem()) {
        <p class="text-secondary">{{ 'Chargement…' | translate }}</p>
      }
    </div>
  `,
})
export class WallsPage {
  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly toasts = inject(Toasts);
  private readonly park = inject(Park);
  private readonly clock = inject(Clock);

  protected readonly busy = signal(false);
  protected readonly walls = httpResource<WallScreen[]>(() => '/api/walls');
  protected readonly list = latest(this.walls);
  private readonly reload = reloader(this.walls);
  protected readonly problem = computed(() => (this.walls.error() ? errorMessage(this.walls.error()) : null));
  protected readonly full = computed(() => (this.list()?.length ?? 0) >= MAX_WALLS);

  constructor() {
    const live = inject(Live);
    effect(() => {
      if (live.changes() > 0) untracked(this.reload);
    });
    // Un écran tout juste créé : son code est proposé aussitôt.
    const created = inject(Router).currentNavigation()?.extras.state?.['link'] as WallScreen | undefined;
    if (created) void this.link(created);
  }

  protected readonly rows = computed(() => {
    const now = this.clock.now();
    return (this.list() ?? []).map((wall) => {
      const count = wall.widgets.length;
      const buttons = wall.widgets.filter(isCommand).length;
      return {
        wall,
        state: wall.linked ? t('Reliée') : t('Aucune tablette'),
        where: [
          wall.placeIds.map((id) => this.park.placeName(id)).join(', '),
          count > 1 ? t('{{count}} widgets', { count }) : t('{{count}} widget', { count }),
        ].filter(Boolean).join(' · '),
        options: [
          buttons > 1 ? t('{{count}} boutons', { count: buttons }) : buttons ? t('{{count}} bouton', { count: buttons }) : t('Lecture seule'),
          wall.nightFrom ? t('Nuit de {{from}} à {{to}}', { from: wall.nightFrom, to: wall.nightTo }) : t('Sans mode nuit'),
        ].join(' · '),
        seen: wall.lastSeenAt ? t('Vu {{when}}', { when: ago(wall.lastSeenAt, now) }) : t('Jamais vu'),
        labels: {
          more: t('Autres actions pour {{name}}', { name: wall.name }),
          link: t('Relier une tablette à {{name}}', { name: wall.name }),
          edit: t('Modifier {{name}}', { name: wall.name }),
          unlink: t('Délier la tablette de {{name}}', { name: wall.name }),
          remove: t('Supprimer {{name}}', { name: wall.name }),
        },
      };
    });
  });

  protected link(wall: WallScreen): Promise<void> {
    return this.act(async () => {
      const link = await firstValueFrom(this.http.post<WallLink>(`/api/walls/${wall.id}/link`, null));
      void this.dialogs.open(WallLinkDialog, { name: wall.name, link }, true);
    });
  }

  protected actionsFor(wall: WallScreen, labels: { edit: string; unlink: string; remove: string }): MenuAction[] {
    return [
      { icon: 'bi-pencil', name: t('Modifier'), label: labels.edit, link: `/walls/${wall.id}` },
      ...(wall.linked ? [{ icon: 'bi-plug', name: t('Délier'), label: labels.unlink, disabled: this.busy(), run: () => this.unlink(wall) }] : []),
      { icon: 'bi-trash', name: t('Supprimer'), label: labels.remove, disabled: this.busy(), danger: true, run: () => this.remove(wall) },
    ];
  }

  protected async unlink(wall: WallScreen): Promise<void> {
    const sure = await this.dialogs.confirm(
      t('Délier la tablette'),
      t("La tablette de « {{name}} » est coupée tout de suite. L'écran garde ses réglages : une autre tablette pourra être reliée.", { name: wall.name }),
      t('Délier'),
      () => firstValueFrom(this.http.post(`/api/walls/${wall.id}/unlink`, null)),
    );
    if (sure) this.reload();
  }

  protected async remove(wall: WallScreen): Promise<void> {
    const sure = await this.dialogs.confirm(
      t('Supprimer un écran mural'),
      t('« {{name}} » disparaît, et sa tablette est coupée.', { name: wall.name }),
      t('Supprimer'),
      () => firstValueFrom(this.http.delete(`/api/walls/${wall.id}`)),
    );
    if (sure) this.reload();
  }

  private async act(action: () => Promise<unknown>): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    try {
      await action();
      this.reload();
    } catch (error) {
      this.toasts.failure(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }
}
