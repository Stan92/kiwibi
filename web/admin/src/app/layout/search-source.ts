import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Theme } from '@kiwibi/core/theme';
import { t } from '@kiwibi/core/translation';
import { SearchEntry, SearchSource } from '@kiwibi/shared/search/search';
import { SearchPage, pageEntries, themeActions } from '@kiwibi/shared/search/local-entries';
import { OperatorSession } from '../core/session';

/** La recherche de l'administration : ses pages et les choix de thème dans le navigateur, le reste par le serveur. */
@Injectable()
export class AdminSearch implements SearchSource {
  private readonly session = inject(OperatorSession);
  private readonly theme = inject(Theme);
  private readonly http = inject(HttpClient);

  private pages(): SearchPage[] {
    const boss = () => this.session.isSuper();
    return [
      { link: '/dashboard', name: t('Tableau de bord'), icon: 'bi-speedometer', words: t('Mes rappels') },
      { link: '/accounts', name: t('Comptes clients'), icon: 'bi-buildings', words: t('À accompagner') },
      { link: '/map', name: t('Carte'), icon: 'bi-map' },
      { link: '/fleet', name: t('État du parc'), icon: 'bi-heart-pulse' },
      { link: '/catalog', name: t('Catalogue'), icon: 'bi-book', words: t('Mesures, événements, ordres') },
      { link: '/catalog', query: { tab: 'compatible' }, name: t('Appareils compatibles'), icon: 'bi-bag-check', words: t('Marques et modèles, Zigbee'), shown: boss },
      { link: '/announcements', name: t('Annonces'), icon: 'bi-megaphone' },
      { link: '/help', name: t("Demandes d'aide"), icon: 'bi-chat-dots', words: t('Support') },
      { link: '/questions', name: t('Questions sans réponse'), icon: 'bi-patch-question', words: t('Kiwa') },
      { link: '/operators', name: t('Collaborateurs'), icon: 'bi-person-badge', shown: boss },
      { link: '/service', name: t('État du service'), icon: 'bi-hdd-rack', words: t('Sauvegardes, disque, e-mails, certificats'), shown: boss },
      { link: '/settings', name: t('@settings'), icon: 'bi-sliders', words: t('Seuils, intelligence artificielle'), shown: boss },
      { link: '/journal', name: t('Journal'), icon: 'bi-journal-text' },
      { link: '/account', name: t('Mon compte'), icon: 'bi-person-gear', words: t('Mot de passe, double authentification') },
    ];
  }

  local(): SearchEntry[] {
    return [...pageEntries(this.pages()), ...themeActions(this.theme)];
  }

  remote(query: string): string {
    return `/api/search?q=${encodeURIComponent(query)}`;
  }

  /** Ouvrir un résultat est noté au journal : chercher une adresse est un accès à une donnée personnelle. */
  opened(entry: SearchEntry, query: string): void {
    this.http.post('/api/search/opened', { query, name: entry.detail ? `${entry.name} (${entry.detail})` : entry.name }).subscribe({ error: () => undefined });
  }

  owner(): string {
    return `admin.${this.session.me()?.id ?? ''}`;
  }
}
