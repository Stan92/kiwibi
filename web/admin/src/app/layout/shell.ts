import { LanguagePicker } from '@kiwibi/shared/language-picker';
import { Assistant } from '@kiwibi/core/assistant';
import { AssistantPanel } from '@kiwibi/layout/assistant-panel';
import { httpResource } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { errorMessage } from '@kiwibi/core/errors';
import { readChoice, saveChoice } from '@kiwibi/core/storage';
import { Theme, ThemeChoice } from '@kiwibi/core/theme';
import { Logo } from '@kiwibi/shared/logo';
import { ToastHost } from '@kiwibi/shared/toast-host';
import { Wordmark } from '@kiwibi/shared/wordmark';
import { BsDropdownModule } from 'ngx-bootstrap/dropdown';
import { filter } from 'rxjs';
import { mark, t } from '@kiwibi/core/translation';
import { TranslatePipe } from '@ngx-translate/core';
import { Options, roleNames } from '../core/models';
import { liveRequest } from '../core/live';
import { OperatorSession } from '../core/session';
import { AdminSearch } from './search-source';
import { SEARCH_SOURCE } from '@kiwibi/shared/search/search';
import { SearchButton } from '@kiwibi/shared/search/search-button';
import { SearchPanel } from '@kiwibi/shared/search/search-panel';

/** La barre du haut (d'une autre couleur que celle de Kiwibi), le menu, et la page choisie. */
@Component({
  imports: [RouterOutlet, RouterLink, RouterLinkActive, AssistantPanel, SearchButton, SearchPanel, BsDropdownModule, LanguagePicker, Logo, ToastHost, TranslatePipe, Wordmark],
  // Avec la session : se déconnecter oublie la conversation ouverte.
  providers: [Assistant, AdminSearch, { provide: SEARCH_SOURCE, useExisting: AdminSearch }],
  host: { '(document:keydown.escape)': 'menuOpen.set(false)' },
  template: `
    <header class="kb-bar">
      <a routerLink="/" class="kb-home" [attr.aria-label]="'Administration de Kiwibi, accueil' | translate">
        <kiwibi-logo /><kiwibi-wordmark [class.d-lg-none]="mini()" /><span class="kb-admin-mark">{{ 'Administration' | translate }}</span>
      </a>
      <button type="button" class="btn d-lg-none" [attr.aria-label]="'Menu' | translate" aria-controls="menu" [attr.aria-expanded]="menuOpen()" (click)="menuOpen.set(!menuOpen())">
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
          [attr.aria-expanded]="talking()" (click)="talking.set(!talking())"
        >
          <i class="bi bi-chat-dots" aria-hidden="true"></i>
        </button>
      }
      @if (session.me(); as me) {
        <div dropdown placement="bottom right" class="kb-me">
          <button dropdownToggle type="button" class="btn" [attr.aria-label]="'Mon profil' | translate" [title]="'Mon profil' | translate">
            <span class="kb-face" aria-hidden="true">{{ initials() }}</span>
          </button>
          <div *dropdownMenu class="dropdown-menu dropdown-menu-end kb-me-menu">
            <div class="kb-me-who">
              <strong class="text-break">{{ me.displayName }}</strong>
              <span class="text-secondary small">{{ roleNames[me.role] | translate }}</span>
            </div>
            <a class="dropdown-item" routerLink="/account"><i class="bi bi-person-gear" aria-hidden="true"></i>{{ 'Mon compte' | translate }}</a>
            <div class="dropdown-divider"></div>
            <div class="kb-me-theme" role="group" [attr.aria-label]="'Thème' | translate" (click)="$event.stopPropagation()">
              @for (theme of themes; track theme.choice) {
                <button type="button" [class.active]="theme.choice === choice()" [attr.aria-pressed]="theme.choice === choice()" (click)="choose(theme.choice)">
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
    <!--
      Reste présent si l'assistant se ferme en route : le message qui l'explique doit se lire. Chargé à la première
      ouverture seulement : il pèse lourd, et beaucoup de collaborateurs ne s'en servent pas.
    -->
    @if (assistant.available() || assistant.turns().length) {
      @defer (when talking()) {
        <kiwibi-assistant-panel [open]="talking()" [admin]="true" (dismiss)="talking.set(false)" />
      }
    }
    <kiwibi-toasts />

    <div class="kb-body" [class.mini]="mini()">
      @if (menuOpen()) {
        <div class="kb-veil d-lg-none" (click)="menuOpen.set(false)"></div>
      }
      <aside class="kb-sidebar" id="menu" [class.open]="menuOpen()">
        @if (session.me(); as me) {
          <div class="kb-profile">
            <span class="kb-face" aria-hidden="true">{{ initials() }}</span>
            <a class="kb-who" routerLink="/account" [attr.aria-label]="myAccount(me.displayName)" [title]="'Mon compte' | translate">
              <strong class="text-break">{{ me.displayName }}</strong>
              <span class="text-secondary small">{{ roleNames[me.role] | translate }}</span>
            </a>
          </div>
        }
        <nav class="kb-menu" [attr.aria-label]="'Menu principal' | translate">
          <a routerLink="/dashboard" routerLinkActive="active" ariaCurrentWhenActive="page">
            <i class="bi bi-speedometer2" aria-hidden="true"></i><span class="label">{{ 'Tableau de bord' | translate }}</span>
          </a>
          <a routerLink="/accounts" routerLinkActive="active" ariaCurrentWhenActive="page">
            <i class="bi bi-buildings" aria-hidden="true"></i><span class="label">{{ 'Comptes clients' | translate }}</span>
          </a>
          <a routerLink="/invitations" routerLinkActive="active" ariaCurrentWhenActive="page">
            <i class="bi bi-envelope-plus" aria-hidden="true"></i><span class="label">{{ 'Invitations' | translate }}</span>
          </a>
          <a routerLink="/map" routerLinkActive="active" ariaCurrentWhenActive="page">
            <i class="bi bi-map" aria-hidden="true"></i><span class="label">{{ 'Carte' | translate }}</span>
          </a>
          <a routerLink="/fleet" routerLinkActive="active" ariaCurrentWhenActive="page">
            <i class="bi bi-heart-pulse" aria-hidden="true"></i><span class="label">{{ 'État du parc' | translate }}</span>
          </a>
          <a routerLink="/catalog" routerLinkActive="active" ariaCurrentWhenActive="page">
            <i class="bi bi-book" aria-hidden="true"></i><span class="label">{{ 'Catalogue' | translate }}</span>
          </a>
          <a routerLink="/announcements" routerLinkActive="active" ariaCurrentWhenActive="page">
            <i class="bi bi-megaphone" aria-hidden="true"></i><span class="label">{{ 'Annonces' | translate }}</span>
          </a>
          <a routerLink="/help" routerLinkActive="active" ariaCurrentWhenActive="page">
            <i class="bi bi-chat-dots" aria-hidden="true"></i><span class="label">{{ 'Demandes d\\'aide' | translate }}
              @if (waiting()) { <span class="count on" [attr.aria-label]="'{{count}} en attente' | translate: { count: waiting() }">{{ waiting() }}</span> }
            </span>
          </a>
          <a routerLink="/questions" routerLinkActive="active" ariaCurrentWhenActive="page">
            <i class="bi bi-patch-question" aria-hidden="true"></i><span class="label">{{ 'Questions sans réponse' | translate }}</span>
          </a>
          @if (session.isSuper()) {
            <a routerLink="/service" routerLinkActive="active" ariaCurrentWhenActive="page">
              <i class="bi bi-hdd-rack" aria-hidden="true"></i><span class="label">{{ 'État du service' | translate }}</span>
            </a>
            <a routerLink="/operators" routerLinkActive="active" ariaCurrentWhenActive="page">
              <i class="bi bi-person-badge" aria-hidden="true"></i><span class="label">{{ 'Collaborateurs' | translate }}</span>
            </a>
            <a routerLink="/settings" routerLinkActive="active" ariaCurrentWhenActive="page">
              <i class="bi bi-sliders" aria-hidden="true"></i><span class="label">{{ '@settings' | translate }}</span>
            </a>
          }
          <a routerLink="/journal" routerLinkActive="active" ariaCurrentWhenActive="page">
            <i class="bi bi-journal-text" aria-hidden="true"></i><span class="label">{{ 'Journal' | translate }}</span>
          </a>
          <!-- nginx n'ouvre Grafana qu'aux super administrateurs : le lien n'est montré qu'à eux. -->
          @if (grafana(); as url) {
            <a [href]="url" target="_blank" rel="noopener noreferrer" [attr.aria-label]="'Grafana, dans un nouvel onglet' | translate">
              <i class="bi bi-graph-up" aria-hidden="true"></i><span class="label">Grafana<i class="bi bi-box-arrow-up-right ms-2 small" aria-hidden="true"></i></span>
            </a>
          }
        </nav>
      </aside>

      <main class="kb-page">
        @if (problem(); as message) {
          <div class="kb-alert m-3" role="alert"><i class="bi bi-exclamation-triangle" aria-hidden="true"></i>{{ message }}</div>
        }
        <router-outlet />
      </main>
    </div>
    <!-- Hors de la grille du menu et de la page : sinon elle y prendrait une case. -->
    <kiwibi-search-panel />
  `,
})
export class Shell {
  protected readonly session = inject(OperatorSession);
  protected readonly assistant = inject(Assistant);
  private readonly theme = inject(Theme);
  /** Le volet de l'assistant est ouvert. */
  protected readonly talking = signal(false);
  protected readonly roleNames = roleNames;
  private readonly options = httpResource<Options>(() => (this.session.isSuper() ? '/api/options' : undefined));
  /** Les demandes d'aide qui attendent une réponse, relues quand Kiwibi annonce un changement. */
  private readonly waitingResource = httpResource<number>(liveRequest(() => (this.session.signedIn() ? '/api/help/waiting' : undefined)));
  protected readonly waiting = computed(() => (this.waitingResource.hasValue() ? this.waitingResource.value() : 0));
  /** L'adresse de Grafana, pour un super administrateur, si l'installation en a un. */
  protected readonly grafana = computed(() => (this.options.hasValue() ? this.options.value().grafanaUrl : null));
  protected readonly themes: { choice: ThemeChoice; name: string; icon: string }[] = [
    { choice: 'light', name: mark('Clair'), icon: 'bi-sun' },
    { choice: 'dark', name: mark('Sombre'), icon: 'bi-moon-stars' },
    { choice: 'auto', name: mark('Auto'), icon: 'bi-circle-half' },
  ];
  protected readonly choice = this.theme.choice;
  protected readonly menuOpen = signal(false);
  protected readonly mini = signal(readChoice('admin-menu') === 'mini');
  protected readonly problem = signal<string | null>(null);
  /** Pas de photo ici : les initiales. */
  protected readonly initials = computed(() =>
    (this.session.me()?.displayName ?? '').split(/\s+/).filter(Boolean).slice(0, 2).map((w) => w[0].toUpperCase()).join(''),
  );

  constructor() {
    inject(Router)
      .events.pipe(filter((e) => e instanceof NavigationEnd), takeUntilDestroyed())
      .subscribe(() => {
        this.menuOpen.set(false);
        // À côté de la page, l'assistant reste ouvert ; sur téléphone, il la cacherait.
        if (matchMedia('(max-width: 991.98px)').matches) this.talking.set(false);
      });
  }

  protected myAccount(name: string): string {
    return t('Mon compte, {{name}}', { name });
  }

  protected resize(): void {
    this.mini.update((mini) => !mini);
    saveChoice('admin-menu', this.mini() ? 'mini' : 'full');
  }

  protected choose(choice: ThemeChoice): void {
    this.theme.choose(choice);
  }

  protected async logout(): Promise<void> {
    try {
      await this.session.logout();
    } catch (error) {
      this.problem.set(t('Déconnexion impossible. {{reason}}', { reason: errorMessage(error) }));
    }
  }
}
