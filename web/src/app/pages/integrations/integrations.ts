import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { errorMessage } from '../../core/errors';
import { Clock } from '../../core/clock';
import { ago } from '../../core/format';
import { latest } from '../../core/latest';
import { Live } from '../../core/live';
import { Park } from '../../core/park';
import { reloader } from '../../core/refresh';
import { Toasts } from '../../core/toasts';
import { t } from '../../core/translation';
import { Webhook, pauseNames, webhookKinds } from '../../core/webhooks';
import { Band } from '../../shared/band';
import { Dialogs } from '../../shared/dialogs';
import { MenuAction, MoreMenu } from '../../shared/more-menu';
import { AttemptsDialog } from './attempts-dialog';
import { DataAccess } from './data-access';
import { IntegrationHelp } from './integration-help';
import { SecretDialog } from './secret-dialog';
import { WebhookDialog } from './webhook-dialog';

/** Les intégrations : ce qui vient lire les mesures, et les webhooks qui préviennent les outils du client (n8n, Make, Zapier, Home Assistant…). */
@Component({
  imports: [Band, DataAccess, IntegrationHelp, MoreMenu, TranslatePipe],
  template: `
    <kiwibi-band [heading]="'Intégrations' | translate" />
    <div class="kb-content">
      @if (problem(); as message) {
        <div class="kb-alert" role="alert">
          <i class="bi bi-exclamation-triangle" aria-hidden="true"></i>
          <span class="flex-grow-1">{{ message }}</span>
          <button type="button" class="btn btn-plain" (click)="hooks.reload()">{{ 'Réessayer' | translate }}</button>
        </div>
      }
      <kiwibi-data-access />
      <section class="card mb-4" [attr.aria-label]="'Webhooks' | translate">
        <div class="card-header kb-head">
          <h2 class="h3 mb-0">{{ 'Webhooks' | translate }}</h2>
          <button type="button" class="btn btn-primary" [disabled]="full()" (click)="add()">
            <i class="bi bi-plus-lg me-2" aria-hidden="true"></i>{{ 'Ajouter un webhook' | translate }}
          </button>
        </div>
        <p class="card-body small text-secondary mb-0" [class.pb-0]="!rows().length">
          {{ "Quand quelque chose arrive, Kiwibi appelle l'adresse de votre outil avec un message JSON signé. 10 webhooks au plus." | translate }}
        </p>
        @if (rows().length) {
          <ul class="list-unstyled mb-0">
            @for (row of rows(); track row.hook.id) {
              <li class="card-body border-top kb-openable">
                <div class="d-flex align-items-start gap-3">
                  <div class="flex-grow-1 min-w-0">
                    <div class="d-flex flex-wrap align-items-center gap-2">
                      <button type="button" class="kb-open text-break" (click)="edit(row.hook)">{{ row.hook.name }}</button>
                      <span class="badge" [class]="row.badge">{{ row.state }}</span>
                    </div>
                    <div class="small kb-code text-break text-secondary">{{ row.hook.url }}</div>
                    <div class="small text-secondary">{{ row.kinds }}</div>
                    <div class="small text-secondary">{{ row.where }}</div>
                    <div class="small" [class.text-danger]="row.failing" [class.text-secondary]="!row.failing">{{ row.health }}</div>
                  </div>
                  <kiwibi-more [label]="row.labels.more" [actions]="actionsFor(row.hook, row.labels)" />
                </div>
              </li>
            }
          </ul>
        } @else if (list()) {
          <p class="card-body text-secondary mb-0">{{ 'Aucun webhook pour le moment.' | translate }}</p>
        } @else if (!problem()) {
          <p class="card-body text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
        }
      </section>
      <kiwibi-integration-help />
    </div>
  `,
})
export class IntegrationsPage {
  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly toasts = inject(Toasts);
  private readonly park = inject(Park);
  private readonly clock = inject(Clock);

  protected readonly busy = signal(false);
  protected readonly hooks = httpResource<Webhook[]>(() => '/api/webhooks');
  protected readonly list = latest(this.hooks);
  private readonly reload = reloader(this.hooks);
  protected readonly problem = computed(() => (this.hooks.error() ? errorMessage(this.hooks.error()) : null));
  protected readonly full = computed(() => (this.list()?.length ?? 0) >= 10);

  constructor() {
    const live = inject(Live);
    effect(() => {
      if (live.changes() > 0) untracked(this.reload);
    });
  }

  protected readonly rows = computed(() => {
    const now = this.clock.now();
    return (this.list() ?? []).map((hook) => {
    const paused = hook.state === 'paused';
    const failing = !paused && !!hook.failingSince;
    return {
      hook,
      failing,
      state: paused ? t(pauseNames[hook.pausedBecause ?? 'manual']) : failing ? t('En échec') : t('Actif'),
      badge: paused ? 'text-bg-secondary' : failing ? 'text-bg-danger' : 'text-bg-success',
      kinds: webhookKinds.filter((k) => hook.kinds.includes(k.kind)).map((k) => t(k.name)).join(' · '),
      where: hook.placeIds.length ? hook.placeIds.map((id) => this.park.placeName(id)).join(', ') : t('Tout le compte'),
      health: failing
        ? t('En échec depuis {{when}} · {{count}} en attente', { when: ago(hook.failingSince, now), count: hook.waiting })
        : hook.lastSuccessAt ? t('Dernier envoi reçu {{when}}', { when: ago(hook.lastSuccessAt, now) }) : t('Aucun envoi reçu pour le moment'),
      labels: {
        test: t('Envoyer un essai à {{name}}', { name: hook.name }),
        log: t('Journal des envois de {{name}}', { name: hook.name }),
        edit: t('Modifier {{name}}', { name: hook.name }),
        pause: paused ? t('Reprendre {{name}}', { name: hook.name }) : t('Mettre en pause {{name}}', { name: hook.name }),
        pauseTitle: paused ? t('Reprendre') : t('Mettre en pause'),
        more: t('Autres actions pour {{name}}', { name: hook.name }),
        secret: t('Nouveau secret pour {{name}}', { name: hook.name }),
        remove: t('Supprimer {{name}}', { name: hook.name }),
      },
    };
    });
  });

  protected actionsFor(hook: Webhook, labels: Record<'test' | 'log' | 'edit' | 'pause' | 'pauseTitle' | 'secret' | 'remove', string>): MenuAction[] {
    const [paused, disabled] = [hook.state === 'paused', this.busy()];
    return [
      { icon: 'bi-pencil', name: t('Modifier'), label: labels.edit, run: () => this.edit(hook) },
      { icon: 'bi-send', name: t('Envoyer un essai'), label: labels.test, disabled: disabled || paused, run: () => this.test(hook) },
      { icon: 'bi-journal-text', name: t('Journal'), label: labels.log, run: () => this.log(hook) },
      { icon: paused ? 'bi-play-circle' : 'bi-pause-circle', name: labels.pauseTitle, label: labels.pause, disabled, run: () => this.pause(hook) },
      { icon: 'bi-key', name: t('Nouveau secret'), label: labels.secret, disabled, run: () => this.renew(hook) },
      { icon: 'bi-trash', name: t('Supprimer'), label: labels.remove, disabled, danger: true, run: () => this.remove(hook) },
    ];
  }

  protected async add(): Promise<void> {
    const dialog = await this.dialogs.open(WebhookDialog, {}, true);
    if (!dialog.created) return;
    this.reload();
    await this.dialogs.open(SecretDialog, { secret: dialog.created.secret });
  }

  protected async edit(hook: Webhook): Promise<void> {
    if ((await this.dialogs.open(WebhookDialog, { hook }, true)).done) this.reload();
  }

  protected log(hook: Webhook): void {
    void this.dialogs.open(AttemptsDialog, { hook }, true);
  }

  protected test(hook: Webhook): Promise<void> {
    return this.act(async () => {
      await firstValueFrom(this.http.post(`/api/webhooks/${hook.id}/test`, null));
      this.toasts.success(t("Essai envoyé à « {{name}} ». Le journal dira ce que l'outil a répondu.", { name: hook.name }));
    });
  }

  protected pause(hook: Webhook): Promise<void> {
    return this.act(() => firstValueFrom(this.http.post(`/api/webhooks/${hook.id}/pause`, { paused: hook.state !== 'paused' })));
  }

  protected async renew(hook: Webhook): Promise<void> {
    const sure = await this.dialogs.confirm(
      t('Nouveau secret'),
      t("L'ancien secret ne signera plus rien : pensez à mettre le nouveau dans « {{name}} ».", { name: hook.name }),
      t('Renouveler'),
      async () => {
        const answer = await firstValueFrom(this.http.post<{ secret: string }>(`/api/webhooks/${hook.id}/secret`, null));
        void this.dialogs.open(SecretDialog, { secret: answer.secret });
      },
    );
    if (sure) this.reload();
  }

  protected async remove(hook: Webhook): Promise<void> {
    const sure = await this.dialogs.confirm(
      t('Supprimer un webhook'),
      t('« {{name}} » ne sera plus appelé, et son journal disparaît.', { name: hook.name }),
      t('Supprimer'),
      () => firstValueFrom(this.http.delete(`/api/webhooks/${hook.id}`)),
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
