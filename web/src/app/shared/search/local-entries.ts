import { Theme, ThemeChoice } from '../../core/theme';
import { t } from '../../core/translation';
import { SearchEntry } from './search';

const themes: { choice: ThemeChoice; name: () => string; icon: string }[] = [
  { choice: 'light', name: () => t('Thème clair'), icon: 'bi-sun' },
  { choice: 'dark', name: () => t('Thème sombre'), icon: 'bi-moon-stars' },
  { choice: 'auto', name: () => t('Thème automatique'), icon: 'bi-circle-half' },
];

/** Les thèmes qu'on n'a pas : des actions trouvées par la recherche, dans les deux applications. */
export const themeActions = (theme: Theme): SearchEntry[] => {
  const group = t('Actions');
  return themes
    .filter((th) => th.choice !== theme.choice())
    .map((th) => ({ key: `theme:${th.choice}`, group, icon: th.icon, name: th.name(), run: () => theme.choose(th.choice) }));
};

/** Une page de menu, avec les mêmes conditions que le menu. */
export interface SearchPage {
  link: string;
  /** L'onglet à ouvrir. */
  query?: Record<string, string>;
  name: string;
  icon: string;
  /** D'autres mots qui y mènent. */
  words?: string;
  shown?: () => boolean;
}

export const pageEntries = (pages: readonly SearchPage[]): SearchEntry[] => {
  const group = t('Pages');
  return pages
    .filter((p) => !p.shown || p.shown())
    .map((p) => ({ key: `page:${p.link}${p.query ? JSON.stringify(p.query) : ''}`, group, icon: p.icon, name: p.name, detail: p.words, link: p.link, query: p.query }));
};
