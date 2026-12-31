import { HttpClient, httpResource } from '@angular/common/http';
import { Injectable, computed, effect, inject, untracked } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Dialogs } from '../shared/dialogs';
import { errorMessage } from './errors';
import { latest } from './latest';
import { Live } from './live';
import { reloader } from './refresh';
import { Session } from './session';
import { Toasts } from './toasts';
import { t } from './translation';

export type TrashKind = 'device' | 'place' | 'alertRule' | 'scenario' | 'schedule' | 'scene';

export interface TrashItem {
  kind: TrashKind;
  id: string;
  name: string;
  /** L'appareil visé, ou l'appareil lui-même. */
  device: string | null;
  place: string | null;
  /** Pour une programmation : le code de l'ordre. */
  order: string | null;
  deletedAt: string;
  deletedBy: string | null;
  /** Le moment où il sera effacé pour de bon. */
  erasedAt: string;
}

/** Ce qu'il faut pour mettre un élément à la corbeille depuis sa page. */
export interface TrashRequest {
  kind: TrashKind;
  id: string;
  name: string;
  heading: string;
  /** Ce qui se passe ; la phrase sur la restauration est ajoutée. */
  text: string;
  /** L'adresse de sa suppression. */
  url: string;
  /** Relit la page, après la mise à la corbeille comme après « Annuler ». */
  after?: () => unknown;
}

/** La corbeille : mettre, restaurer, et son compteur dans le menu. */
@Injectable({ providedIn: 'root' })
export class Trash {
  private readonly session = inject(Session);
  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly toasts = inject(Toasts);
  /** Seuls les administrateurs ont une corbeille, et une assistance qui peut modifier le compte. */
  readonly open = computed(() => this.session.canManage());
  private readonly resource = httpResource<number>(() => (this.open() ? '/api/trash/count' : undefined));
  private readonly answer = latest(this.resource, this.session.profile);
  readonly count = computed(() => this.answer() ?? 0);
  private readonly reload = reloader(this.resource);

  constructor() {
    const live = inject(Live);
    effect(() => {
      if (live.changes() > 0) untracked(this.reload);
    });
  }

  /** Demande confirmation, met à la corbeille, puis propose d'annuler quelques secondes. Rend vrai si c'est fait. */
  async put(request: TrashRequest): Promise<boolean> {
    const done = await this.dialogs.confirm(
      request.heading,
      `${request.text} ${t('Vous pourrez le restaurer depuis la corbeille pendant 30 jours.')}`,
      t('Mettre à la corbeille'),
      () => firstValueFrom(this.http.delete(request.url)),
    );
    if (!done) return false;
    this.reload();
    request.after?.();
    this.toasts.offer(t('« {{name}} » est à la corbeille.', { name: request.name }), {
      label: t('@undo'),
      run: async () => {
        try {
          await this.restore(request.kind, request.id);
          this.toasts.success(t('« {{name}} » est restauré.', { name: request.name }));
          request.after?.();
        } catch (error) {
          this.toasts.failure(errorMessage(error));
        }
      },
    });
    return true;
  }

  async restore(kind: TrashKind, id: string): Promise<void> {
    await firstValueFrom(this.http.post(`/api/trash/${kind}/${encodeURIComponent(id)}/restore`, null));
    this.reload();
  }

  /** Après un effacement fait depuis la page « Corbeille ». */
  changed(): void {
    this.reload();
  }
}
