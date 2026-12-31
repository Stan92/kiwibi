import { HttpClient, httpResource } from '@angular/common/http';
import { Component, computed, inject, input, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { errorMessage } from '@kiwibi/core/errors';
import { dateTime } from '@kiwibi/core/format';
import { latest } from '@kiwibi/core/latest';
import { Page } from '@kiwibi/core/models';
import { mark, t } from '@kiwibi/core/translation';
import { Pager } from '@kiwibi/shared/pager';
import { firstValueFrom } from 'rxjs';
import { liveRequest } from '../../core/live';
import { AccountSupport } from './account-support';

interface Grant {
  openedAt: string;
  endsAt: string;
  reason: string | null;
  photos: boolean;
  changes: boolean;
}

type EventKind = 'opened' | 'extended' | 'changed' | 'closed' | 'ended' | 'asked' | 'sessionOpened' | 'viewed' | 'modified';

interface GrantEvent {
  at: string;
  kind: EventKind;
  by: string | null;
  subject: string | null;
}

const kindNames: Record<EventKind, string> = {
  opened: mark('Accès ouvert'),
  extended: mark('Durée changée'),
  changed: mark('Droits changés'),
  closed: mark('Accès fermé'),
  ended: mark('Accès arrivé à son terme'),
  asked: mark('Accès demandé'),
  sessionOpened: mark('Entrée dans le compte'),
  viewed: mark('Appareil consulté'),
  modified: mark('Modification'),
};

/**
 * L'accès d'assistance du compte : ouvert par le client seul. S'il l'est, un collaborateur entre dans Kiwibi avec ses
 * droits ; sinon, il peut le lui demander. Ce qui s'y est fait se lit comme le client le lit.
 */
@Component({
  selector: 'kiwibi-assistance-card',
  imports: [Pager, TranslatePipe],
  template: `
    <section class="card" [attr.aria-label]="'Assistance' | translate">
      <div class="card-header kb-head">
        <h2 class="h3 mb-0">{{ 'Assistance' | translate }}</h2>
        @if (state(); as s) {
          <div class="ms-auto d-flex gap-2 flex-wrap">
            @if (s.open) {
              @if (s.canEnter) {
                <button type="button" class="btn btn-primary" [disabled]="busy()" (click)="enter()">
                  <i class="bi bi-box-arrow-up-right me-1" aria-hidden="true"></i>{{ 'Ouvrir Kiwibi pour ce compte' | translate }}
                </button>
              }
            } @else {
              <button type="button" class="btn btn-plain" (click)="ask()">{{ 'Demander un accès' | translate }}</button>
            }
          </div>
        }
      </div>
      <div class="card-body pt-0">
        @if (problem(); as message) {
          <div class="kb-alert mb-3" role="alert"><i class="bi bi-exclamation-triangle" aria-hidden="true"></i>{{ message }}</div>
        }
        @if (state(); as s) {
          @if (s.open; as g) {
            <p>
              <span class="kb-state">{{ 'Ouvert par le client' | translate }}</span>
              {{ "Jusqu'au {{date}}" | translate: { date: date(g.endsAt) } }} ·
              @if (g.changes) { {{ 'Modifications permises' | translate }} } @else { {{ 'Lecture seule' | translate }} }
              @if (g.photos) { · {{ 'Photos permises' | translate }} }
            </p>
            @if (g.reason) {
              <p class="text-secondary">{{ 'Motif du client : {{reason}}' | translate: { reason: g.reason } }}</p>
            }
          } @else {
            <p><span class="kb-state off">{{ 'Fermé' | translate }}</span> {{ "Seul le client peut l'ouvrir, dans « Mon compte »." | translate }}</p>
          }
        }
        @if (history(); as found) {
          @if (found.items.length) {
            <ul class="list-unstyled mb-0">
              @for (e of found.items; track $index) {
                <li class="mb-2">
                  <strong>{{ kindNames[e.kind] | translate }}</strong>
                  @if (e.subject) { · {{ e.subject }} }
                  <div class="small text-secondary">{{ date(e.at) }}@if (e.by) { · {{ e.by }} }</div>
                </li>
              }
            </ul>
            @if (found.total > found.size) {
              <kiwibi-pager [label]="'événements' | translate" [current]="found.number" [total]="found.total" [size]="found.size" (choose)="page.set($event)" />
            }
          }
        }
      </div>
    </section>
  `,
})
export class AssistanceCard {
  private readonly http = inject(HttpClient);
  private readonly support = inject(AccountSupport);

  readonly accountId = input.required<string>();
  protected readonly kindNames = kindNames;
  protected readonly busy = signal(false);
  protected readonly failure = signal<string | null>(null);

  private readonly resource = httpResource<{ open: Grant | null; canEnter: boolean }>(
    liveRequest(() => `/api/accounts/${this.accountId()}/assistance`, () => this.accountId()));
  protected readonly state = latest(this.resource, () => this.accountId());

  protected readonly page = signal(1);
  protected readonly history = latest(httpResource<Page<GrantEvent>>(liveRequest(
    () => ({ url: `/api/accounts/${this.accountId()}/assistance/events`, params: { page: this.page() } }), () => this.accountId())));

  protected readonly problem = computed(() => this.failure() ?? (this.resource.error() ? errorMessage(this.resource.error()) : null));

  protected date(at: string): string {
    return dateTime(at);
  }

  /**
   * L'onglet s'ouvre tout de suite, pendant le clic : ouvert après la réponse, le navigateur le bloquerait. Il ne
   * garde aucun lien avec cette page.
   */
  protected async enter(): Promise<void> {
    this.failure.set(null);
    const tab = window.open('', '_blank');
    this.busy.set(true);
    try {
      const link = await firstValueFrom(this.http.post<{ url: string }>(`/api/accounts/${this.accountId()}/assistance/enter`, null));
      if (!tab) {
        this.failure.set(t("Le navigateur a bloqué le nouvel onglet : autorisez-le pour ce site, puis réessayez."));
        return;
      }
      tab.opener = null;
      tab.location.href = link.url;
    } catch (error) {
      tab?.close();
      this.failure.set(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }

  protected ask(): Promise<void> {
    return this.support.withReason('askAssistance', null, {
      heading: t('Demander un accès'), label: t('Envoyer la demande'),
      text: t("Le client reçoit un e-mail avec votre prénom et ce motif. Rien n'est ouvert tant qu'il n'a pas accepté."),
    });
  }
}
