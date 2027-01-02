import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, effect, inject, untracked } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { Clock } from '../../core/clock';
import { errorMessage } from '../../core/errors';
import { ago, dateOnly } from '../../core/format';
import { latest } from '../../core/latest';
import { Live } from '../../core/live';
import { Park } from '../../core/park';
import { reloader } from '../../core/refresh';
import { t } from '../../core/translation';
import { Dialogs } from '../../shared/dialogs';
import { MenuAction, MoreMenu } from '../../shared/more-menu';
import { DataGuideDialog, DataKeyDialog } from './data-key-dialogs';

interface DataKey {
  id: string;
  name: string;
  /** Les derniers caractères de sa clé. */
  hint: string;
  placeIds: string[];
  by: string | null;
  createdAt: string;
  lastReadAt: string | null;
  endsAt: string | null;
}

const forgotten = 90 * 24 * 3_600_000;

/** Les accès en lecture : un tableur ou un programme du client y lit ses mesures avec sa propre clé. */
@Component({
  selector: 'kiwibi-data-access',
  imports: [MoreMenu, TranslatePipe],
  template: `
    <section class="card mb-4" [attr.aria-label]="'Accès en lecture' | translate">
      <div class="card-header kb-head">
        <h2 class="h3 mb-0">{{ 'Accès en lecture' | translate }}</h2>
        <button type="button" class="btn btn-primary" [disabled]="full()" (click)="add()">
          <i class="bi bi-plus-lg me-2" aria-hidden="true"></i>{{ 'Créer un accès' | translate }}
        </button>
      </div>
      <p class="card-body small text-secondary mb-0" [class.pb-0]="!rows().length">
        {{ "Excel, Power BI ou votre programme lisent vos mesures et vos pannes, sans rien pouvoir changer. Rien de confidentiel n'est donné. 10 accès au plus." | translate }}
      </p>
      @if (problem(); as message) {
        <p class="card-body text-danger mb-0" role="alert">{{ message }}</p>
      } @else if (rows().length) {
        <ul class="list-unstyled mb-0">
          @for (row of rows(); track row.key.id) {
            <li class="card-body border-top">
              <div class="d-flex align-items-start gap-3">
                <div class="flex-grow-1 min-w-0">
                  <div class="d-flex flex-wrap align-items-center gap-2">
                    <span class="fw-semibold text-break">{{ row.key.name }}</span>
                    @if (row.ended) { <span class="badge text-bg-secondary">{{ 'Terminé' | translate }}</span> }
                  </div>
                  <div class="small text-secondary">{{ row.where }}</div>
                  <div class="small text-secondary">{{ row.origin }}</div>
                  <div class="small text-secondary">{{ row.read }}</div>
                  @if (row.ends) { <div class="small text-secondary">{{ row.ends }}</div> }
                  @if (row.forgotten) { <div class="small">{{ "Pas utilisé depuis 3 mois : retirez-le s'il ne sert plus." | translate }}</div> }
                </div>
                <kiwibi-more [label]="row.more" [actions]="row.actions" />
              </div>
            </li>
          }
        </ul>
      } @else {
        <p class="card-body text-secondary mb-0">{{ list() ? ('Aucun accès pour le moment.' | translate) : ('Chargement…' | translate) }}</p>
      }
    </section>
  `,
})
export class DataAccess {
  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly park = inject(Park);
  private readonly clock = inject(Clock);

  private readonly keys = httpResource<DataKey[]>(() => '/api/data-keys');
  protected readonly list = latest(this.keys);
  private readonly reload = reloader(this.keys);
  protected readonly problem = computed(() => (this.keys.error() ? errorMessage(this.keys.error()) : null));
  protected readonly full = computed(() => (this.list()?.length ?? 0) >= 10);

  constructor() {
    const live = inject(Live);
    effect(() => {
      if (live.changes() > 0) untracked(this.reload);
    });
  }

  protected readonly rows = computed(() => {
    const now = this.clock.now();
    return (this.list() ?? []).map((key) => {
      const end = key.endsAt ? new Date(key.endsAt).getTime() : null;
      const ended = end !== null && end <= now;
      const day = end === null ? '' : dateOnly(new Date(end - 1000).toISOString()); // le dernier jour est compris
      const more: MenuAction[] = [
        { icon: 'bi-list-ol', name: t('Marche à suivre'), label: t('Marche à suivre pour {{name}}', { name: key.name }), run: () => this.guide() },
        { icon: 'bi-trash', name: t('Retirer'), label: t('Retirer {{name}}', { name: key.name }), danger: true, run: () => this.remove(key) },
      ];
      return {
        key, ended, actions: more,
        where: key.placeIds.length ? key.placeIds.map((id) => this.park.placeName(id)).join(', ') : t('Tout le compte'),
        origin: key.by
          ? t('Créé par {{name}} · clé finissant par {{hint}}', { name: key.by, hint: key.hint })
          : t('Clé finissant par {{hint}}', { hint: key.hint }),
        read: key.lastReadAt ? t('Dernière lecture {{when}}', { when: ago(key.lastReadAt, now) }) : t('Jamais utilisé'),
        ends: end === null || ended ? null : t("Jusqu'au {{day}}", { day }),
        forgotten: !ended && now - new Date(key.lastReadAt ?? key.createdAt).getTime() > forgotten,
        more: t('Autres actions pour {{name}}', { name: key.name }),
      };
    });
  });

  protected async add(): Promise<void> {
    const dialog = await this.dialogs.open(DataKeyDialog, {});
    if (!dialog.created) return;
    this.reload();
    this.guide(dialog.created);
  }

  private guide(key = ''): void {
    void this.dialogs.open(DataGuideDialog, { key }, true);
  }

  private async remove(key: DataKey): Promise<void> {
    const sure = await this.dialogs.confirm(
      t('Retirer un accès'),
      t('« {{name}} » ne pourra plus rien lire, tout de suite. Les chiffres déjà lus restent dans vos fichiers.', { name: key.name }),
      t('Retirer'),
      () => firstValueFrom(this.http.delete(`/api/data-keys/${key.id}`)),
    );
    if (sure) this.reload();
  }
}
