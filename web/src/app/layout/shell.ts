import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, effect, inject, linkedSignal, signal, untracked } from '@angular/core';
import { NavigationEnd, Router, RouterLink, RouterOutlet } from '@angular/router';
import { BsDropdownModule } from 'ngx-bootstrap/dropdown';
import { filter } from 'rxjs';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { errorMessage } from '../core/errors';
import { Live } from '../core/live';
import { OpenAlerts } from '../core/alerts';
import { Trash } from '../core/trash';
import { Assistant } from '../core/assistant';
import { Park } from '../core/park';
import { SandboxExit } from '../core/sandbox-exit';
import { Session } from '../core/session';
import { StatusPage } from '../core/status-page';
import { readChoice, saveChoice } from '../core/storage';
import { Theme, ThemeChoice } from '../core/theme';
import { UnseenEvents } from '../core/unseen';
import { Visits } from '../core/visits';
import { Logo } from '../shared/logo';
import { ToastHost } from '../shared/toast-host';
import { Wordmark } from '../shared/wordmark';
import { Dialogs } from '../shared/dialogs';
import { Face } from '../shared/face';
import { Announcement } from '../shared/announcement';
import { LanguagePicker } from '../shared/language-picker';
import { TranslatePipe } from '@ngx-translate/core';
import { mark, t } from '../core/translation';
import { roleNames } from '../core/models';
import { dateTime } from '../core/format';
import { AvatarDialog } from './avatar-dialog';
import { AssistantPanel } from './assistant-panel';
import { KiwibiSearch } from './search-source';
import { SEARCH_SOURCE } from '../shared/search/search';
import { SearchButton } from '../shared/search/search-button';
import { SearchPanel } from '../shared/search/search-panel';
import { EventsPanel } from './events-panel';

/** Une page dans le menu. */
interface MenuPage {
  link: string;
  /** D'autres adresses qui en font partie. */
  also?: string[];
  icon: string;
  name: string;
  count?: number;
  /** Ce que l'on compte, pour un lecteur d'écran. */
  unit?: string;
  urgent?: boolean;
}

/** La barre du haut, le menu avec le profil, et la page choisie. */
@Component({
  imports: [
    NgTemplateOutlet, RouterOutlet, RouterLink, Announcement, AssistantPanel, SearchButton, SearchPanel, BsDropdownModule, EventsPanel, Face, LanguagePicker, Logo,
    ToastHost, TranslatePipe, Wordmark,
  ],
  // Avec la session : se déconnecter oublie la conversation ouverte.
  providers: [Assistant, UnseenEvents, Visits, KiwibiSearch, { provide: SEARCH_SOURCE, useExisting: KiwibiSearch }],
  host: { '(document:keydown.escape)': 'close()' },
  template: `
    <header class="kb-bar">
      <a routerLink="/" class="kb-home" [attr.aria-label]="'Kiwibi, accueil' | translate">
        <kiwibi-logo /><kiwibi-wordmark [class.d-lg-none]="mini()" />
      </a>
      <button
        type="button" class="btn d-lg-none" [attr.aria-label]="'Menu' | translate" aria-controls="menu"
        [attr.aria-expanded]="menuOpen()" (click)="menuOpen.set(!menuOpen())"
      >
        <i class="bi bi-list" aria-hidden="true"></i>
      </button>
      <button
        type="button" class="btn d-none d-lg-inline-block" aria-controls="menu" [attr.aria-expanded]="!mini()"
        [attr.aria-label]="mini() ? ('Agrandir le menu' | translate) : ('Réduire le menu' | translate)"
        [title]="mini() ? ('Agrandir le menu' | translate) : ('Réduire le menu' | translate)" (click)="resize()"
      >
        <i class="bi bi-list" aria-hidden="true"></i>
      </button>

      <span class="ms-auto"></span>
      <kiwibi-search-button />
      <kiwibi-language-picker />
      @if (assistant.available()) {
        <button
          type="button" class="btn" [attr.aria-label]="'Assistant' | translate" [title]="'Assistant' | translate"
          [attr.aria-expanded]="panel() === 'assistant'" (click)="toggle('assistant')"
        >
          <i class="bi bi-chat-dots" aria-hidden="true"></i>
        </button>
      }
      <button
        type="button" class="btn kb-bell" [title]="'Derniers événements' | translate"
        [attr.aria-label]="bellLabel()"
        [attr.aria-expanded]="panel() === 'events'" (click)="toggle('events')"
      >
        <i class="bi bi-bell" aria-hidden="true"></i>
        @if (unseen.count(); as count) {
          <span class="kb-bell-count" aria-hidden="true">{{ count > 99 ? '99+' : count }}</span>
        }
      </button>
      @if (profile(); as me) {
        <div dropdown placement="bottom right" class="kb-me">
          <button dropdownToggle type="button" class="btn" [attr.aria-label]="'Mon profil' | translate" [title]="'Mon profil' | translate">
            <kiwibi-face [person]="me" />
          </button>
          <div *dropdownMenu class="dropdown-menu dropdown-menu-end kb-me-menu">
            <div class="kb-me-who">
              <strong class="text-break">{{ me.displayName }}</strong>
              <span class="text-secondary small">{{ roleNames[me.role] | translate }} · {{ me.accountName }}</span>
            </div>
            @if (session.member()) {
              <a class="dropdown-item" routerLink="/account"><i class="bi bi-person-gear" aria-hidden="true"></i>{{ 'Mon compte' | translate }}</a>
              <button type="button" class="dropdown-item" (click)="openPhoto()">
                <i class="bi bi-image" aria-hidden="true"></i>{{ 'Changer ma photo' | translate }}
              </button>
              <a class="dropdown-item" routerLink="/support"><i class="bi bi-life-preserver" aria-hidden="true"></i>{{ 'Aide et support' | translate }}</a>
            }
            @if (statusPage.url(); as url) {
              <a class="dropdown-item" [href]="url" target="_blank" rel="noopener"><i class="bi bi-activity" aria-hidden="true"></i>{{ 'État du service' | translate }}</a>
            }
            <div class="dropdown-divider"></div>
            <!-- Un clic dans le choix du thème ne referme pas le menu : on voit le résultat aussitôt. -->
            <div class="kb-me-theme" role="group" [attr.aria-label]="'Thème' | translate" (click)="$event.stopPropagation()">
              @for (theme of themes; track theme.choice) {
                <button
                  type="button" [class.active]="theme.choice === choice()" [attr.aria-pressed]="theme.choice === choice()"
                  (click)="choose(theme.choice)"
                >
                  <i class="bi" [class]="theme.icon" aria-hidden="true"></i>{{ theme.name | translate }}
                </button>
              }
            </div>
            <div class="dropdown-divider"></div>
            <button type="button" class="dropdown-item text-danger" (click)="logout()">
              <i class="bi bi-box-arrow-right" aria-hidden="true"></i>{{ 'Se déconnecter' | translate }}
            </button>
          </div>
        </div>
      }
    </header>
    <kiwibi-events-panel [open]="panel() === 'events'" (dismiss)="show(null)" />
    <!-- Reste présent si l'assistant se ferme en route : le message qui l'explique doit se lire. -->
    @if (assistant.available() || assistant.turns().length) {
      <kiwibi-assistant-panel [open]="panel() === 'assistant'" [proposes]="session.canManage()" (dismiss)="panel.set(null)" />
    }
    <kiwibi-toasts />

    <div class="kb-body" [class.mini]="mini()">
      @if (menuOpen()) {
        <div class="kb-veil d-lg-none" (click)="menuOpen.set(false)"></div>
      }
      <aside class="kb-sidebar" id="menu" [class.open]="menuOpen()">
        @if (profile(); as me) {
          <div class="kb-profile">
            <button type="button" [attr.aria-label]="'Votre photo' | translate" [title]="'Votre photo' | translate" [disabled]="!session.member()" (click)="openPhoto()"><kiwibi-face [person]="me" /></button>
            <a class="kb-who" [routerLink]="session.member() ? '/account' : null" [attr.aria-label]="'Mon compte, {{name}}' | translate: { name: me.displayName }" [title]="'Mon compte' | translate">
              <strong class="text-break">{{ me.displayName }}</strong>
              <span class="text-secondary small">{{ roleNames[me.role] | translate }}</span>
            </a>
          </div>
        }
        <nav class="kb-menu" [attr.aria-label]="'Menu principal' | translate">
          @for (page of mainPages(); track page.link) {
            <ng-container [ngTemplateOutlet]="entry" [ngTemplateOutletContext]="{ $implicit: page, sub: false }" />
          }
          @if (managePages().length) {
            <button type="button" aria-controls="manage" [attr.aria-expanded]="managing()" (click)="fold()">
              <i class="bi bi-gear" aria-hidden="true"></i>
              <span class="label">{{ 'Gérer' | translate }}<i class="bi ms-auto" [class]="managing() ? 'bi-chevron-up' : 'bi-chevron-down'" aria-hidden="true"></i></span>
            </button>
            <div id="manage" [hidden]="!managing()">
              @for (page of managePages(); track page.link) {
                <ng-container [ngTemplateOutlet]="entry" [ngTemplateOutletContext]="{ $implicit: page, sub: true }" />
              }
            </div>
          }
          <ng-template #entry let-page let-sub="sub">
            <a [routerLink]="page.link" [class.sub]="sub" [class.active]="isOn(page)" [attr.aria-current]="isOn(page) ? 'page' : null">
              <i class="bi" [class]="page.icon" aria-hidden="true"></i>
              <span class="label">{{ page.name }}
                @if (page.count) {
                  <span class="count" [class.on]="page.urgent">{{ page.count }}<span class="visually-hidden">{{ page.unit }}</span></span>
                }
              </span>
            </a>
          </ng-template>
        </nav>
      </aside>

      <main class="kb-page">
        <kiwibi-announcement />
        @if (session.sandbox()) {
          <div class="kb-alert kb-trial m-3" role="status">
            <i class="bi bi-hourglass-split" aria-hidden="true"></i>
            <span>
              <strong>{{ "Espace d'essai" | translate }}</strong> ·
              @if (session.profile()?.expiresAt; as end) { {{ "Il sera effacé le {{date}}, avec tout ce qu'il contient." | translate: { date: dateTime(end) } }} }
              <button type="button" class="btn btn-link p-0 align-baseline" (click)="sandboxExit.erase()">{{ 'Effacer maintenant' | translate }}</button>
            </span>
          </div>
        } @else if (session.demo()) {
          <div class="kb-alert kb-trial m-3" role="status">
            <i class="bi bi-easel" aria-hidden="true"></i>
            <span><strong>{{ 'Compte de démonstration' | translate }}</strong> · {{ 'Remis à zéro chaque nuit.' | translate }}</span>
          </div>
        }
        @if (session.assistance(); as help) {
          <div class="kb-alert m-3" role="status">
            <i class="bi bi-life-preserver" aria-hidden="true"></i>
            <span>
              <strong>{{ 'Assistance Kiwibi' | translate }}</strong> ·
              @if (help.changes) { {{ 'Modifications permises' | translate }} } @else { {{ 'Lecture seule' | translate }} }
              @if (help.photos) { · {{ 'Photos permises' | translate }} }
              · {{ "Jusqu'au {{date}}" | translate: { date: dateTime(help.endsAt) } }}
            </span>
          </div>
        }
        @if (problem(); as message) {
          <div class="kb-alert m-3" role="status">
            <i class="bi bi-wifi-off" aria-hidden="true"></i>{{ message }}
          </div>
        }
        <router-outlet />
      </main>
    </div>
    <!-- Hors de la grille du menu et de la page : sinon elle y prendrait une case. -->
    <kiwibi-search-panel />
  `,
})
export class Shell {
  protected readonly session = inject(Session);
  protected readonly sandboxExit = inject(SandboxExit);
  protected readonly park = inject(Park);
  protected readonly alerts = inject(OpenAlerts);
  protected readonly trash = inject(Trash);
  protected readonly statusPage = inject(StatusPage);
  protected readonly assistant = inject(Assistant);
  protected readonly unseen = inject(UnseenEvents);
  private readonly live = inject(Live);
  /** Créé avec le cadre : quelle que soit la page ouverte, la personne est là. */
  private readonly visits = inject(Visits);
  private readonly theme = inject(Theme);
  private readonly dialogs = inject(Dialogs);

  protected readonly roleNames = roleNames;
  protected readonly dateTime = dateTime;
  protected readonly profile = this.session.profile;

  protected readonly themes: { choice: ThemeChoice; name: string; icon: string }[] = [
    { choice: 'light', name: mark('Clair'), icon: 'bi-sun' },
    { choice: 'dark', name: mark('Sombre'), icon: 'bi-moon-stars' },
    { choice: 'auto', name: mark('Auto'), icon: 'bi-circle-half' },
  ];
  protected readonly choice = this.theme.choice;
  protected readonly bellLabel = computed(() => {
    const count = this.unseen.count();
    if (!count) return t('Derniers événements');
    return count > 1 ? t('Derniers événements, {{count}} nouveaux', { count }) : t('Derniers événements, 1 nouveau');
  });

  private readonly router = inject(Router);
  /** L'adresse affichée, sans ses paramètres. */
  private readonly path = signal(pathOf(this.router.url));
  protected readonly mainPages = computed<MenuPage[]>(() => [
    { link: '/dashboard', icon: 'bi-house', name: t('Accueil') },
    { link: '/devices', icon: 'bi-cpu', name: t('Appareils') },
    { link: '/automations', icon: 'bi-diagram-2', name: t('Automatismes') },
    { link: '/alerts', icon: 'bi-bell', name: t('Alertes'), count: this.alerts.count() ?? 0, unit: t(' en cours'), urgent: true },
    { link: '/places', also: ['/map'], icon: 'bi-geo-alt', name: t('Lieux et carte') },
    { link: '/help', icon: 'bi-question-circle', name: t('Aide') },
  ]);
  /** Ce que l'on ouvre de temps en temps. Vide pour un simple utilisateur : « Gérer » n'apparaît pas. */
  protected readonly managePages = computed<MenuPage[]>(() => {
    const manager = this.session.canManage();
    const member = manager && this.session.member();
    // Un webhook ou une tablette font sortir des données du compte : jamais pendant une assistance.
    const outside = member && !this.session.sandbox();
    return [
      ...(this.session.isSuper() ? [{ link: '/rooms', icon: 'bi-house-gear', name: t('Pièces') }] : []),
      ...(member ? [{ link: '/modes', icon: 'bi-house-heart', name: t('Modes de la maison') }] : []),
      ...(member ? [{ link: '/users', icon: 'bi-people', name: t('Utilisateurs') }, { link: '/sign-ins', icon: 'bi-door-open', name: t('Connexions') }] : []),
      ...(outside ? [{ link: '/walls', icon: 'bi-tablet-landscape', name: t('Écrans muraux') }, { link: '/integrations', icon: 'bi-plug', name: t('Intégrations') }] : []),
      ...(manager ? [{ link: '/fleet', icon: 'bi-heart-pulse', name: t('État du parc') }] : []),
      ...(member ? [{ link: '/history', icon: 'bi-clock-history', name: t('Historique') }] : []),
      ...(this.trash.open() ? [{ link: '/trash', icon: 'bi-trash', name: t('Corbeille'), count: this.trash.count() ?? 0, unit: t(' éléments') }] : []),
    ];
  });
  /** « Gérer » s'ouvre de lui-même sur une de ses pages ; sinon, comme on l'a laissé dans ce navigateur. */
  protected readonly managing = linkedSignal({
    source: () => this.managePages().some((page) => this.isOn(page)),
    computation: (inside) => inside || readChoice('manage') === 'open',
  });

  protected isOn(page: MenuPage): boolean {
    return [page.link, ...(page.also ?? [])].some((link) => this.path() === link || this.path().startsWith(`${link}/`));
  }

  protected fold(): void {
    this.managing.update((open) => !open);
    saveChoice('manage', this.managing() ? 'open' : 'closed');
  }

  /** Sur mobile, le menu s'ouvre par-dessus la page. */
  protected readonly menuOpen = signal(false);
  /** Sur grand écran, il se réduit à ses icônes. Ce choix est gardé dans le navigateur. */
  protected readonly mini = signal(readChoice('menu') === 'mini');
  /** Le volet ouvert à droite : un seul à la fois. */
  protected readonly panel = signal<'events' | 'assistant' | null>(null);
  private readonly logoutError = signal<string | null>(null);
  protected readonly problem = computed(
    () =>
      this.logoutError() ??
      (this.live.online()
        ? null
        : t('La liaison avec le serveur est coupée. Les informations affichées peuvent être anciennes.')),
  );

  constructor() {
    this.router.events
      .pipe(filter((e) => e instanceof NavigationEnd), takeUntilDestroyed())
      .subscribe((e) => {
        this.path.set(pathOf(e.urlAfterRedirects));
        this.menuOpen.set(false);
        // À côté de la page, l'assistant reste ouvert pour vérifier sa réponse ; sur téléphone, il la cacherait.
        if (this.panel() === 'events' || matchMedia('(max-width: 991.98px)').matches) this.show(null);
      });
  }

  /** Une page a une demande pour l'assistant. */
  private readonly bring = effect(() => {
    if (this.assistant.wanted() !== null) untracked(() => this.show('assistant'));
  });

  protected close(): void {
    this.menuOpen.set(false);
    this.show(null);
  }

  protected toggle(panel: 'events' | 'assistant'): void {
    this.show(this.panel() === panel ? null : panel);
  }

  /** Ce qui arrive pendant que le volet des événements est ouvert est vu, lui aussi. */
  protected show(panel: 'events' | 'assistant' | null): void {
    if (this.panel() === 'events' || panel === 'events') this.unseen.markSeen();
    // Refermé sans avoir donné son accord : la demande ne partira pas plus tard.
    if (panel !== 'assistant') this.assistant.wanted.set(null);
    this.panel.set(panel);
  }

  protected openPhoto(): void {
    void this.dialogs.open(AvatarDialog, {});
  }

  protected resize(): void {
    this.mini.update((mini) => !mini);
    saveChoice('menu', this.mini() ? 'mini' : 'full');
  }

  protected choose(choice: ThemeChoice): void {
    this.theme.choose(choice);
  }

  protected async logout(): Promise<void> {
    try {
      await this.session.logout();
    } catch (error) {
      this.logoutError.set(t('Déconnexion impossible. {{reason}}', { reason: errorMessage(error) }));
    }
  }
}

const pathOf = (url: string): string => url.split(/[?#]/)[0];
