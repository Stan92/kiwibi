import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { errorMessage } from '../core/errors';
import { Schedule } from '../core/schedules';
import { Toasts } from '../core/toasts';
import { t } from '../core/translation';
import { Trash } from '../core/trash';
import { MenuAction } from './more-menu';

/** Le menu d'une commande programmée : celui de la page d'un appareil, et celui de « Automatismes » pour une pièce. */
@Injectable({ providedIn: 'root' })
export class ScheduleActions {
  private readonly http = inject(HttpClient);
  private readonly trash = inject(Trash);
  private readonly toasts = inject(Toasts);

  of(one: Schedule, name: string, when: string, edit: () => unknown, reload: () => void): MenuAction[] {
    const toggle = () => this.toggle(one, reload);
    return [
      { icon: 'bi-pencil', name: t('Modifier'), label: t('Modifier {{name}}', { name }), run: edit },
      ...(!one.enabled ? [{ icon: 'bi-play-circle', name: t('Reprendre'), label: t('Reprendre {{name}}', { name }), run: toggle }]
        : one.nextAt ? [{ icon: 'bi-pause-circle', name: t('Suspendre'), label: t('Suspendre {{name}}', { name }), run: toggle }] : []),
      {
        icon: 'bi-trash', name: t('Mettre à la corbeille'), label: t('Mettre {{name}} à la corbeille', { name }), danger: true,
        run: () => this.trash.put({
          kind: 'schedule', id: one.id, name,
          heading: t('Mettre une programmation à la corbeille'),
          text: t('« {{name}} » ({{when}}) ne partira plus.', { name, when }),
          url: `/api/schedules/${one.id}`,
          after: reload,
        }),
      },
    ];
  }

  private async toggle(schedule: Schedule, reload: () => void): Promise<void> {
    try {
      await firstValueFrom(this.http.put(`/api/schedules/${schedule.id}/enabled`, { enabled: !schedule.enabled }));
    } catch (error) {
      this.toasts.failure(errorMessage(error));
    }
    reload();
  }
}
