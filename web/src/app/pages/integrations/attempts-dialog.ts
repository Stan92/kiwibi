import { httpResource } from '@angular/common/http';
import { Component, computed, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { dateTime } from '../../core/format';
import { latest } from '../../core/latest';
import { Page } from '../../core/models';
import { t } from '../../core/translation';
import { Webhook, WebhookAttempt, errorNames, resultNames } from '../../core/webhooks';
import { DialogBase } from '../../shared/dialog-base';
import { DialogFrame } from '../../shared/dialog-frame';
import { Pager } from '../../shared/pager';

/** Le journal des envois d'un webhook : 30 jours, du plus récent au plus ancien, avec ce qui a été envoyé. */
@Component({
  imports: [DialogFrame, Pager, TranslatePipe],
  template: `
    <kiwibi-dialog [heading]="'Journal des envois' | translate" [label]="'Fermer' | translate" [closeOnly]="true" (save)="close()" (cancel)="close()">
      <p class="small text-secondary">{{ hook.name }} · {{ '30 derniers jours' | translate }}</p>
      @if (rows().length) {
        <ul class="list-unstyled mb-0">
          @for (row of rows(); track row.id) {
            <li class="border-top py-2">
              <div class="d-flex flex-wrap gap-2 align-items-baseline">
                <i class="bi" [class]="row.icon" aria-hidden="true"></i>
                <strong>{{ row.result }}</strong>
                <span class="small text-secondary">{{ row.when }} · {{ row.kind }} · {{ row.detail }}</span>
              </div>
              <button type="button" class="btn btn-link btn-sm p-0" [attr.aria-expanded]="open() === row.id" (click)="open.set(open() === row.id ? null : row.id)">
                {{ open() === row.id ? ('Cacher le contenu' | translate) : ('Voir le contenu envoyé' | translate) }}
              </button>
              @if (open() === row.id) {
                <pre class="kb-code small bg-body-tertiary p-2 mb-0 overflow-auto">{{ row.body }}</pre>
              }
            </li>
          }
        </ul>
      } @else if (list()) {
        <p class="text-secondary mb-0">{{ 'Aucun envoi pour le moment. « Envoyer un essai » en fait un.' | translate }}</p>
      } @else {
        <p class="text-secondary mb-0">{{ 'Chargement…' | translate }}</p>
      }
      @if (list(); as found) {
        <kiwibi-pager [label]="'envois' | translate" [current]="found.number" [total]="found.total" [size]="found.size" (choose)="page.set($event)" />
      }
    </kiwibi-dialog>
  `,
})
export class AttemptsDialog extends DialogBase {
  hook!: Webhook;

  protected readonly page = signal(1);
  protected readonly open = signal<string | null>(null);
  private readonly items = httpResource<Page<WebhookAttempt>>(() => ({ url: `/api/webhooks/${this.hook.id}/attempts`, params: { page: this.page() } }));
  protected readonly list = latest(this.items);

  protected readonly rows = computed(() => (this.list()?.items ?? []).map((a) => ({
    id: a.id,
    icon: a.result === 'delivered' ? 'bi-check-circle text-success' : 'bi-x-circle text-danger',
    result: t(resultNames[a.result]),
    when: dateTime(a.at),
    kind: a.kind,
    detail: [
      a.status ? t('Réponse {{status}}', { status: a.status }) : a.error && errorNames[a.error] ? t(errorNames[a.error]) : t('Pas de réponse'),
      t('essai n° {{number}}', { number: a.number }),
      t('{{ms}} ms', { ms: a.durationMs }),
    ].join(' · '),
    body: pretty(a.body),
  })));
}

function pretty(body: string): string {
  try {
    return JSON.stringify(JSON.parse(body), null, 2);
  } catch {
    return body;
  }
}
