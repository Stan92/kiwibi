import { Injectable, inject } from '@angular/core';
import { guideCards } from '../core/guides';
import { Session } from '../core/session';
import { Theme } from '../core/theme';
import { t } from '../core/translation';
import { Trash } from '../core/trash';
import { SearchEntry, SearchSource } from '../shared/search/search';
import { SearchPage, pageEntries, themeActions } from '../shared/search/local-entries';

/** La recherche de Kiwibi : ses pages et les choix de thème dans le navigateur, le reste par le serveur. */
@Injectable()
export class KiwibiSearch implements SearchSource {
  private readonly session = inject(Session);
  private readonly trash = inject(Trash);
  private readonly theme = inject(Theme);

  private readonly manager = () => this.session.canManage() && this.session.member();

  private pages(): SearchPage[] {
    return [
      { link: '/dashboard', name: t('Accueil'), icon: 'bi-house', words: t('Tableau de bord, favoris') },
      { link: '/devices', name: t('Appareils'), icon: 'bi-cpu', words: t('Cartes') },
      { link: '/map', name: t('Carte'), icon: 'bi-map' },
      { link: '/places', name: t('Lieux'), icon: 'bi-geo-alt' },
      { link: '/alerts', name: t('Alertes'), icon: 'bi-bell', words: t('Règles') },
      { link: '/automations', name: t('Automatismes'), icon: 'bi-diagram-2', words: t('Scénarios, programmations') },
      { link: '/integrations', name: t('Intégrations'), icon: 'bi-plug', words: t('Webhooks, accès en lecture, Excel, Power BI'), shown: this.manager },
      { link: '/walls', name: t('Écrans muraux'), icon: 'bi-tablet-landscape', words: t('Tablette au mur, widgets'), shown: this.manager },
      { link: '/trash', name: t('Corbeille'), icon: 'bi-trash', shown: () => this.trash.open() },
      { link: '/users', name: t('Utilisateurs'), icon: 'bi-people', words: t('Membres, invitations'), shown: this.manager },
      { link: '/sign-ins', name: t('Connexions'), icon: 'bi-door-open', shown: this.manager },
      { link: '/fleet', name: t('État du parc'), icon: 'bi-heart-pulse' },
      { link: '/history', name: t('Historique'), icon: 'bi-clock-history', words: t('Réglages changés'), shown: this.manager },
      { link: '/account', name: t('Mon compte'), icon: 'bi-person-gear', words: t('Mot de passe, double authentification, e-mails, notifications, taille du texte, contraste'), shown: () => this.session.member() },
      { link: '/help', name: t('Aide'), icon: 'bi-question-circle', words: t('Installer, brancher, guide, mode d\'emploi') },
      ...guideCards.map((card) => ({ link: `/help/${card.code}`, name: t(card.name), icon: card.icon, words: `${t(card.detail)} ${t(card.words)}` })),
      { link: '/support', name: t('Aide et support'), icon: 'bi-life-preserver', words: t('Écrire au support'), shown: () => this.session.member() },
    ];
  }

  local(): SearchEntry[] {
    return [...pageEntries(this.pages()), ...themeActions(this.theme)];
  }

  remote(query: string): string {
    return `/api/search?q=${encodeURIComponent(query)}`;
  }

  owner(): string {
    return this.session.profile()?.id ?? '';
  }
}
