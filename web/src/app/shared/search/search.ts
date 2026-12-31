import { Injectable, InjectionToken, signal } from '@angular/core';
import { readChoice, saveChoice } from '../../core/storage';

/** Un résultat : une page, une action, ou une chose trouvée par le serveur. */
export interface SearchEntry {
  /** Unique dans une recherche : sert aussi à reconnaître une recherche récente. */
  key: string;
  /** Le nom du groupe, déjà traduit (« Pages », « Appareils »…). */
  group: string;
  icon: string;
  name: string;
  /** Une ligne de précision. */
  detail?: string;
  /** Où aller ; absent pour une action. */
  link?: string;
  query?: Record<string, string>;
  /** Une action faite sur place (« Changer de thème ») : jamais gardée dans les récentes. */
  run?: () => void;
}

/** Ce que chaque application donne à la recherche : ses pages et actions, cherchées dans le navigateur. */
export interface SearchSource {
  /** Recalculé à chaque recherche : les droits et la langue du moment. */
  local(): SearchEntry[];
  /** Qui cherche : ses recherches récentes ne se montrent qu'à lui, même dans un navigateur partagé. */
  owner(): string;
  /** L'adresse du serveur pour cette recherche ; absente : rien n'est demandé au serveur. */
  remote?(query: string): string | null;
  /** Appelé quand un résultat est ouvert (pas une page ni une action) ; `query` est vide pour une recherche récente. */
  opened?(entry: SearchEntry, query: string): void;
}

export const SEARCH_SOURCE = new InjectionToken<SearchSource>('SEARCH_SOURCE');

/** 5 par groupe au plus. */
export const perGroup = 5;
/** À partir de 2 caractères, le serveur est interrogé. */
export const minLength = 2;
const recentCount = 5;

/** Sans majuscules ni accents, pour que « electricite » trouve « Électricité ». */
export const fold = (text: string): string => text.normalize('NFD').replace(/\p{M}/gu, '').toLocaleLowerCase();

/** Chaque mot tapé se trouve dans le nom ou la précision, dans n'importe quel ordre. */
export function matches(entry: Pick<SearchEntry, 'name' | 'detail'>, query: string): boolean {
  const words = fold(query).split(/\s+/).filter(Boolean);
  if (!words.length) return false;
  const text = fold(`${entry.name} ${entry.detail ?? ''}`);
  return words.every((w) => text.includes(w));
}

/** Les groupes dans l'ordre où ils arrivent, 5 résultats chacun au plus. */
export function grouped(entries: readonly SearchEntry[]): { group: string; entries: SearchEntry[] }[] {
  const groups = new Map<string, SearchEntry[]>();
  for (const e of entries) {
    const list = groups.get(e.group) ?? [];
    if (list.length < perGroup) list.push(e);
    groups.set(e.group, list);
  }
  return [...groups].map(([group, list]) => ({ group, entries: list }));
}

type Kept = Omit<SearchEntry, 'run'>;

/** Les 5 derniers résultats ouverts, gardés dans ce navigateur seulement. */
export function readRecent(owner: string): Kept[] {
  try {
    const kept = JSON.parse(readChoice(`search-recent.${owner}`) ?? '[]') as Kept[];
    return Array.isArray(kept) ? kept.filter((k) => k && typeof k.key === 'string' && typeof k.link === 'string') : [];
  } catch {
    return [];
  }
}

export function keepRecent(owner: string, entry: SearchEntry): void {
  if (entry.run || !entry.link) return;
  const { run: _, ...kept } = entry;
  saveChoice(`search-recent.${owner}`, JSON.stringify([kept, ...readRecent(owner).filter((k) => k.key !== entry.key)].slice(0, recentCount)));
}

/** Ouvre et ferme la fenêtre de recherche, depuis la loupe ou le clavier. */
@Injectable({ providedIn: 'root' })
export class Search {
  readonly opened = signal(false);

  open(): void {
    this.opened.set(true);
  }

  close(): void {
    this.opened.set(false);
  }
}
