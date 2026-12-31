import { HttpClient, httpResource } from '@angular/common/http';
import { Injectable, computed, effect, inject, signal } from '@angular/core';
import { latest } from '@kiwibi/core/latest';
import { Page } from '@kiwibi/core/models';
import { Toasts } from '@kiwibi/core/toasts';
import { Dialogs } from '@kiwibi/shared/dialogs';
import { t } from '@kiwibi/core/translation';
import { firstValueFrom } from 'rxjs';
import { MemberRow, RequestView, SupportKind, supportNames } from '../../core/models';
import { liveRequest } from '../../core/live';
import { SupportDialog } from '../support-dialog';

/**
 * Les demandes faites à Kiwibi pour le compte de la fiche, depuis l'en-tête ou un onglet. Leur résultat est annoncé
 * par un message bref quand Kiwibi l'a écrit.
 */
@Injectable()
export class AccountSupport {
  private readonly http = inject(HttpClient);
  private readonly dialogs = inject(Dialogs);
  private readonly toasts = inject(Toasts);

  private readonly source = signal<() => string>(() => '');
  private readonly accountId = computed(() => this.source()());
  /** Augmente à chaque demande déposée : les onglets concernés se relisent. */
  readonly asked = signal(0);

  /** Les plus récentes suffisent : une demande déposée d'ici est forcément en tête. */
  private readonly latest = latest(
    httpResource<Page<RequestView>>(liveRequest(() => (this.accountId() ? `/api/accounts/${this.accountId()}/requests` : undefined), () => this.accountId())),
    () => this.accountId(),
  );
  private waiting = new Set<string>();

  constructor() {
    effect(() => {
      this.asked();
      const page = this.latest();
      if (!page) return;
      for (const r of page.items.filter((r) => r.outcome && this.waiting.has(r.id))) {
        if (r.outcome === 'done') this.toasts.success(t('{{request}} : fait.', { request: t(supportNames[r.kind]) }));
        else this.toasts.failure(t('{{request}} : {{reason}}', { request: t(supportNames[r.kind]), reason: r.error ?? t('refusé.') }));
      }
      this.waiting = new Set(page.items.filter((r) => !r.outcome).map((r) => r.id));
    });
  }

  /** Le compte de la fiche, donné par la page. */
  follow(accountId: () => string): void {
    this.source.set(accountId);
  }

  /** Une demande qui demande un motif, et parfois le mot de passe du collaborateur. */
  async withReason(kind: SupportKind, member: MemberRow | null, texts: Partial<SupportDialog>): Promise<void> {
    await this.dialogs.open(SupportDialog, {
      ...texts, action: (reason: string, password: string) => this.ask(kind, member, { reason, password }),
    });
  }

  /** La demande part ; son résultat arrive avec le suivi des demandes. */
  async ask(kind: SupportKind, member: MemberRow | null, more: { reason?: string; password?: string } = {}): Promise<void> {
    const made = await firstValueFrom(
      this.http.post<RequestView>(`/api/accounts/${this.accountId()}/requests`, { kind, userId: member?.id ?? null, ...more }));
    this.waiting.add(made.id);
    this.asked.update((n) => n + 1);
  }
}
