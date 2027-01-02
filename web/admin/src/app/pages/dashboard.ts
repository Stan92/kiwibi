import { httpResource } from '@angular/common/http';
import { Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { day } from '@kiwibi/core/format';
import { latest } from '@kiwibi/core/latest';
import { dayOf } from '@kiwibi/shared/date-field';
import { Page } from '@kiwibi/core/models';
import { Band } from '@kiwibi/shared/band';
import { t } from '@kiwibi/core/translation';
import { TranslatePipe } from '@ngx-translate/core';
import { ActionView, Figures, Options, ReminderRow } from '../core/models';
import { liveRequest } from '../core/live';
import { OperatorSession } from '../core/session';
import { ServiceState } from './service';
import { ActionList } from './action-list';
import { CompatibleLists } from './catalog/compatible-tab';

/** L'accueil : les chiffres des comptes clients, la surveillance et les dernières actions, les chiffres suivant en direct ce qu'annonce Kiwibi. */
@Component({
  imports: [ActionList, Band, RouterLink, TranslatePipe],
  template: `
    <kiwibi-band [heading]="'Tableau de bord' | translate" [home]="'Administration' | translate" />
    <div class="kb-content">
      @if (session.me(); as me) {
        @if (!me.twoFactorEnabled) {
          <div class="kb-alert" role="status">
            <i class="bi bi-shield-exclamation" aria-hidden="true"></i>
            <span class="flex-grow-1">{{ 'Votre double authentification est désactivée.' | translate }}</span>
            <a class="btn btn-plain" routerLink="/account">{{ 'La réactiver' | translate }}</a>
          </div>
        }
      }
      @if (service.hasValue() && service.value().level === 'problem') {
        <div class="kb-alert" role="status">
          <i class="bi bi-hdd-rack" aria-hidden="true"></i>
          <span class="flex-grow-1">{{ 'Le serveur de Kiwibi demande votre attention.' | translate }}</span>
          <a class="btn btn-plain" routerLink="/service">{{ 'État du service' | translate }}</a>
        </div>
      }
      @if (compatible.hasValue() && compatible.value().ready) {
        <div class="kb-alert kb-trial" role="status">
          <i class="bi bi-bag-check" aria-hidden="true"></i>
          <span class="flex-grow-1">{{ "Une nouvelle liste d'appareils compatibles est prête à relire." | translate }}</span>
          <a class="btn btn-plain" routerLink="/catalog" [queryParams]="{ tab: 'compatible' }">{{ 'Voir ce qui change' | translate }}</a>
        </div>
      }
      @if (figures()) {
        <div class="kb-stats">
          @for (stat of stats(); track stat.name) {
            <a class="kb-stat" [routerLink]="stat.link" [queryParams]="stat.order ? { order: stat.order } : {}">
              <i class="bi" [class]="stat.icon" aria-hidden="true"></i>
              <strong>{{ stat.value }}</strong>
              <span>{{ stat.name }}@if (stat.detail) {<span class="kb-stat-detail"> {{ stat.detail }}</span>}</span>
            </a>
          }
        </div>
      }
      @if (reminders().length) {
        <section class="card" [attr.aria-label]="'Mes rappels' | translate">
          <div class="card-header kb-head"><h2 class="h3 mb-0">{{ 'Mes rappels' | translate }}</h2></div>
          <ul class="list-group list-group-flush">
            @for (r of reminders(); track r.id) {
              <li class="list-group-item">
                <a class="fw-semibold" [routerLink]="['/accounts', r.accountId]" [queryParams]="{ tab: 'notes' }">{{ r.account }}</a>
                <span class="small text-secondary ms-2">{{ r.when }}</span>
                <div class="kb-note-text">{{ r.text }}</div>
              </li>
            }
          </ul>
        </section>
      }
      <!-- nginx n'ouvre Grafana qu'aux super administrateurs. -->
      @if (session.isSuper() && options.hasValue() && options.value().grafanaUrl; as grafana) {
        <section class="card" [attr.aria-label]="'Surveillance' | translate">
          <div class="card-body d-flex align-items-center gap-3 flex-wrap">
            <i class="bi bi-graph-up fs-3" aria-hidden="true"></i>
            <div class="flex-grow-1">
              <h2 class="h3 mb-1">{{ 'Surveillance' | translate }}</h2>
              <p class="text-secondary mb-0">{{ 'Santé du serveur, journaux et mesures techniques, dans Grafana.' | translate }}</p>
            </div>
            <a class="btn btn-primary" [href]="grafana" target="_blank" rel="noopener noreferrer">
              {{ 'Ouvrir Grafana' | translate }}<i class="bi bi-box-arrow-up-right ms-2" aria-hidden="true"></i>
            </a>
          </div>
        </section>
      }
      <section class="card" [attr.aria-label]="'Dernières actions' | translate">
        <div class="card-header kb-head">
          <h2 class="h3 mb-0">{{ 'Dernières actions' | translate }}</h2>
          <a class="ms-auto" routerLink="/journal">{{ 'Tout le journal' | translate }}</a>
        </div>
        @if (journal.hasValue()) {
          @if (journal.value().items.length) {
            <kiwibi-action-list [actions]="journal.value().items.slice(0, 5)" />
          } @else {
            <p class="card-body text-secondary mb-0">{{ "Rien n'est encore noté." | translate }}</p>
          }
        } @else {
          <p class="card-body text-secondary mb-0">{{ journal.error() ? ('Le journal ne se lit pas pour le moment.' | translate) : ('Chargement…' | translate) }}</p>
        }
      </section>
    </div>
  `,
})
export class Dashboard {
  protected readonly session = inject(OperatorSession);
  protected readonly service = httpResource<ServiceState>(() => (this.session.isSuper() ? '/api/service' : undefined));
  protected readonly compatible = httpResource<CompatibleLists>(() => (this.session.isSuper() ? '/api/compatible' : undefined));
  protected readonly options = httpResource<Options>(() => '/api/options');
  protected readonly journal = httpResource<Page<ActionView>>(() => '/api/journal');
  protected readonly figures = latest(httpResource<Figures>(liveRequest(() => '/api/figures')));
  /** Ses rappels échus au jour de ce navigateur. */
  private readonly remindersResource = httpResource<ReminderRow[]>(liveRequest(() => ({ url: '/api/notes/reminders', params: { today: dayOf(new Date()) } })));
  protected readonly reminders = computed(() =>
    (this.remindersResource.hasValue() ? this.remindersResource.value() : []).map((r) => ({ ...r, when: day(r.remindOn) })));
  private readonly waitingResource = httpResource<number>(liveRequest(() => '/api/help/waiting'));
  private readonly waiting = computed(() => (this.waitingResource.hasValue() ? this.waitingResource.value() : 0));

  protected readonly stats = computed(() => {
    const f = this.figures();
    if (!f) return [];
    return [
      { name: t('Comptes'), value: f.accounts, icon: 'bi-buildings', detail: f.suspended ? (f.suspended > 1 ? t('dont {{count}} suspendus', { count: f.suspended }) : t('dont {{count}} suspendu', { count: f.suspended })) : '', order: null, link: '/accounts' },
      { name: t('Nouveaux ce mois-ci'), value: f.newThisMonth, icon: 'bi-person-plus', detail: '', order: null, link: '/accounts' },
      { name: t('Appareils en ligne'), value: f.online, icon: 'bi-broadcast', detail: t('sur {{total}}', { total: f.devices }), order: 'online', link: '/accounts' },
      { name: t("Appels à l'IA ce mois-ci"), value: f.aiCalls, icon: 'bi-stars', detail: '', order: 'ai', link: '/accounts' },
      { name: t('À accompagner'), value: f.toWelcome, icon: 'bi-life-preserver', detail: '', order: 'welcome', link: '/accounts' },
      { name: t("Demandes d'aide en attente"), value: this.waiting(), icon: 'bi-chat-dots', detail: '', order: null, link: '/help' },
    ];
  });
}
