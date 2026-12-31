import { describe, expect, it, beforeEach } from 'vitest';
import { SearchEntry, fold, grouped, keepRecent, matches, readRecent } from './search';

const entry = (key: string, group = 'Pages', name = key, detail?: string): SearchEntry => ({ key, group, icon: 'bi-x', name, detail, link: `/${key}` });

describe('recherche globale', () => {
  beforeEach(() => localStorage.clear());

  it('trouve sans tenir compte des accents, des majuscules ni de l\'ordre des mots', () => {
    expect(fold('Électricité')).toBe('electricite');
    expect(matches({ name: 'Historique', detail: 'Réglages changés' }, 'reglages HIST')).toBe(true);
    expect(matches({ name: 'Historique' }, 'corbeille')).toBe(false);
    expect(matches({ name: 'Historique' }, '   ')).toBe(false);
  });

  it('garde cinq résultats par groupe, dans l\'ordre où les groupes arrivent', () => {
    const many = [...Array.from({ length: 7 }, (_, i) => entry(`p${i}`)), entry('a', 'Appareils')];
    const groups = grouped(many);
    expect(groups.map((g) => g.group)).toEqual(['Pages', 'Appareils']);
    expect(groups[0].entries).toHaveLength(5);
  });

  it('garde les cinq derniers ouverts, par personne, sans les actions', () => {
    for (let i = 0; i < 7; i++) keepRecent('camille', entry(`p${i}`));
    keepRecent('camille', entry('p3'));
    keepRecent('camille', { ...entry('theme'), run: () => undefined });
    expect(readRecent('camille').map((e) => e.key)).toEqual(['p3', 'p6', 'p5', 'p4', 'p2']);
    expect(readRecent('sacha')).toEqual([]);
  });
});
