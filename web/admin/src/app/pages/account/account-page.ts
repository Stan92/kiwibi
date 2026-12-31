import { HttpErrorResponse, httpResource } from '@angular/common/http';
import { Component, computed, inject, input } from '@angular/core';
import { Router } from '@angular/router';
import { errorMessage } from '@kiwibi/core/errors';
import { dateTime } from '@kiwibi/core/format';
import { latest } from '@kiwibi/core/latest';
import { Band } from '@kiwibi/shared/band';
import { Dialogs } from '@kiwibi/shared/dialogs';
import { PasswordDialog } from '@kiwibi/shared/password-dialog';
import { Tab, TabBar } from '@kiwibi/shared/tab-bar';
import { t } from '@kiwibi/core/translation';
import { TranslatePipe } from '@ngx-translate/core';
import { AccountDetail, NoteRow, firstStepText } from '../../core/models';
import { liveRequest } from '../../core/live';
import { OperatorSession } from '../../core/session';
import { AccountSupport } from './account-support';
import { AssistanceCard } from './assistance-card';
import { DevicesTab } from './devices-tab';
import { MembersTab } from './members-tab';
import { PlacesTab } from './places-tab';
import { NotesTab } from './notes-tab';
import { RequestsTab } from './requests-tab';
import { HelpList } from '../help/help-list';

const when = (date: string | null, none: string): string => (date ? dateTime(date) : none);

/**
 * La fiche d'un compte : son état et ce que le support peut faire, puis ses utilisateurs, appareils, lieux et
 * demandes en onglets, sans les noms qu'il leur donne. Chaque ouverture est écrite au journal.
 */
@Component({
  imports: [AssistanceCard, Band, DevicesTab, MembersTab, NotesTab, PlacesTab, RequestsTab, HelpList, TabBar, TranslatePipe],
  providers: [AccountSupport],
  template: `
    <kiwibi-band
      [heading]="detail()?.account?.name ?? ('Compte' | translate)" [parent]="{ name: 'Comptes clients' | translate, link: '/accounts' }"
      [home]="'Administration' | translate"
    />
    <div class="kb-content">
      @if (problem(); as message) {
        <div class="kb-alert" role="alert">
          <i class="bi bi-exclamation-triangle" aria-hidden="true"></i><span class="flex-grow-1">{{ message }}</span>
        </div>
      }
      @if (view(); as v) {
        <section class="card" [attr.aria-label]="'Le compte' | translate">
          <div class="card-header kb-head">
            <h2 class="h3 mb-0">{{ 'Le compte' | translate }}</h2>
            <div class="ms-auto d-flex gap-2 flex-wrap">
              @if (v.account.kind === 'demo') {
                <button type="button" class="btn btn-primary" (click)="resetDemo()">{{ 'Remettre à zéro' | translate }}</button>
              }
              @if (v.account.suspendedAt) {
                <button type="button" class="btn btn-primary" (click)="resume()">{{ 'Rétablir' | translate }}</button>
              } @else {
                <button type="button" class="btn btn-plain" (click)="suspend()">{{ '@account-suspend' | translate }}</button>
              }
              @if (session.isSuper()) {
                <button type="button" class="btn btn-danger" (click)="remove()">{{ 'Supprimer' | translate }}</button>
              }
            </div>
          </div>
          <dl class="card-body kb-facts mb-0">
            <dt>{{ 'État' | translate }}</dt>
            <dd>
              @if (v.account.suspendedAt) {
                <span class="kb-state off">{{ 'Suspendu depuis le {{date}}' | translate: { date: v.suspended } }}</span>
              } @else {
                <span class="kb-state">{{ 'Actif' | translate }}</span>
              }
            </dd>
            @if (v.account.kind === 'demo') {
              <dt>{{ 'Type' | translate }}</dt><dd>{{ 'Compte de démonstration' | translate }}</dd>
            } @else if (v.account.kind === 'sandbox') {
              <dt>{{ 'Type' | translate }}</dt>
              <dd>{{ 'Espace du bac à sable, effacé le {{date}}' | translate: { date: v.expires } }}</dd>
            }
            <dt>{{ 'Créé le' | translate }}</dt><dd>{{ v.created }}</dd>
            <dt>{{ 'Dernière activité' | translate }}</dt><dd>{{ v.last }}</dd>
            <dt>{{ 'Premier branchement' | translate }}</dt><dd>{{ v.firstStep }}</dd>
            @if (v.help) {
              <dt>{{ "E-mail d'aide" | translate }}</dt><dd>{{ 'Envoyé le {{date}}' | translate: { date: v.help } }}</dd>
            }
            <dt>{{ 'Appareils en ligne' | translate }}</dt><dd>{{ '{{online}} sur {{total}}' | translate: { online: v.account.online, total: v.account.devices } }}</dd>
            @if (v.inTrash) {
              <dt>{{ 'À la corbeille' | translate }}</dt><dd>{{ v.inTrash > 1 ? ('{{count}} appareils' | translate: { count: v.inTrash }) : ('{{count}} appareil' | translate: { count: v.inTrash }) }}</dd>
            }
            @if (v.webhooks) {
              <dt>{{ 'Webhooks' | translate }}</dt>
              <dd>{{ v.webhooksFailing ? ('{{count}}, dont {{failing}} en échec' | translate: { count: v.webhooks, failing: v.webhooksFailing }) : v.webhooks }}</dd>
            }
            <dt>{{ "Appels à l'IA ce mois-ci" | translate }}</dt><dd>{{ v.account.aiCalls }}</dd>
          </dl>
        </section>

        @if (pinned.hasValue() && pinned.value(); as note) {
          <div class="kb-note-pinned" role="note" [attr.aria-label]="'Note épinglée' | translate">
            <span aria-hidden="true">📌</span>
            <div class="flex-grow-1">
              <p class="mb-1 kb-note-text">{{ note.text }}</p>
              <div class="small text-secondary">{{ note.author }}</div>
            </div>
            <button type="button" class="btn btn-sm btn-plain" (click)="open('notes')">{{ 'Toutes les notes' | translate }}</button>
          </div>
        }

        <kiwibi-tab-bar [label]="'Rubriques du compte' | translate" [tabs]="tabs()" [active]="active()" (choose)="open($event)" />
        <div role="tabpanel" [id]="'panel-' + active()" [attr.aria-labelledby]="'tab-' + active()">
          @switch (active()) {
            @case ('members') { <kiwibi-members-tab [accountId]="accountId()" [filter]="q() ?? ''" /> }
            @case ('devices') { <kiwibi-devices-tab [accountId]="accountId()" [filter]="q() ?? ''" /> }
            @case ('places') { <kiwibi-places-tab [accountId]="accountId()" /> }
            @case ('notes') { <kiwibi-notes-tab [accountId]="accountId()" (changed)="notesChanged()" /> }
            @case ('assistance') { <kiwibi-assistance-card [accountId]="accountId()" /> }
            @case ('requests') {
              <h2 class="h4">{{ 'Écrites par le client' | translate }}</h2>
              <kiwibi-help-list [accountId]="accountId()" />
              <h2 class="h4 mt-4">{{ 'Faites à Kiwibi par l\\'équipe' | translate }}</h2>
              <kiwibi-requests-tab [accountId]="accountId()" />
            }
          }
        </div>
      } @else if (!problem()) {
        <p class="text-secondary">{{ 'Chargement…' | translate }}</p>
      }
    </div>
  `,
})
export class AccountDetailPage {
  private readonly router = inject(Router);
  private readonly dialogs = inject(Dialogs);
  private readonly support = inject(AccountSupport);
  protected readonly session = inject(OperatorSession);

  readonly accountId = input.required<string>();
  /** L'onglet ouvert, gardé dans l'adresse (« ?tab=devices ») : un lien peut y mener. */
  readonly tab = input<string>();
  /** Le filtre des onglets « Utilisateurs » et « Appareils », venu de la recherche globale. */
  readonly q = input<string>();

  private readonly resource = httpResource<AccountDetail>(liveRequest(() => `/api/accounts/${this.accountId()}`, () => this.accountId()));
  protected readonly detail = latest(this.resource, () => this.accountId());
  /** 204 sans note épinglée : la valeur est alors vide. */
  protected readonly pinned = httpResource<NoteRow | undefined>(liveRequest(() => `/api/accounts/${this.accountId()}/notes/pinned`, () => this.accountId()));

  constructor() {
    this.support.follow(this.accountId);
  }

  protected readonly tabs = computed<readonly Tab[]>(() => {
    const d = this.detail();
    return [
      { code: 'members', name: t('Utilisateurs'), icon: 'bi-people', count: d?.account.users },
      { code: 'devices', name: t('Appareils'), icon: 'bi-cpu', count: d?.account.devices },
      { code: 'places', name: t('Lieux'), icon: 'bi-geo-alt', count: d?.account.places },
      { code: 'requests', name: t('Demandes'), icon: 'bi-inbox', count: d?.requests },
      { code: 'notes', name: t('Notes'), icon: 'bi-journal-text', count: d?.notes },
      { code: 'assistance', name: t('Assistance'), icon: 'bi-life-preserver' },
    ];
  });
  protected readonly active = computed(() => this.tabs().find((t) => t.code === this.tab())?.code ?? 'members');

  /** Une note ajoutée, épinglée ou supprimée : la note en tête et le nombre de notes se relisent tout de suite. */
  protected notesChanged(): void {
    this.pinned.reload();
    this.resource.reload();
  }

  protected open(tab: string): void {
    void this.router.navigate([], { queryParams: { tab, q: null }, queryParamsHandling: 'merge', replaceUrl: true });
  }

  protected readonly view = computed(() => {
    const d = this.detail();
    if (!d) return null;
    return {
      ...d,
      created: dateTime(d.account.createdAt),
      suspended: when(d.account.suspendedAt, ''),
      expires: when(d.account.expiresAt, ''),
      last: when(d.account.lastActivityAt, t('Aucune')),
      firstStep: firstStepText(d.account),
      help: when(d.helpMailAt, ''),
    };
  });

  protected async suspend(): Promise<void> {
    await this.support.withReason('suspend', null, {
      heading: t('Suspendre le compte'), label: t('@account-suspend'), danger: true,
      text: t("Ses utilisateurs ne pourront plus se servir de Kiwibi et ses cartes seront coupées. Rien n'est effacé ; on peut le rétablir."),
    });
  }

  protected async resetDemo(): Promise<void> {
    await this.dialogs.confirm(t('Remettre à zéro la démonstration'),
      t('Tout ce qui a été fait dans ce compte est effacé, puis son contenu de départ est recréé. Les cartes virtuelles restent reliées.'),
      t('Remettre à zéro'), () => this.support.ask('resetDemo', null));
  }

  protected async resume(): Promise<void> {
    await this.dialogs.confirm(t('Rétablir le compte'), t('Ses utilisateurs et ses cartes retrouvent leur accès, sans nouvelle clé.'), t('Rétablir'),
      () => this.support.ask('resume', null));
  }

  protected async remove(): Promise<void> {
    await this.dialogs.open(PasswordDialog, {
      heading: t('Supprimer le compte'), label: t('Supprimer'), danger: true, passwordLabel: t('Votre mot de passe'),
      text: t('Le compte est effacé avec ses appareils, leur historique, leurs photos et ses utilisateurs. Son super administrateur est prévenu par e-mail.'),
      pledge: t("Le client a demandé la suppression de son compte, et je sais qu'elle est définitive."),
      action: (password: string) => this.support.ask('delete', null, { password }),
    });
  }

  protected readonly problem = computed(() => {
    const error = this.resource.error();
    if (!error) return null;
    return error instanceof HttpErrorResponse && error.status === 404 ? t("Ce compte n'existe plus.") : errorMessage(error);
  });
}
