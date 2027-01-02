import { mark } from './translation';

/** Ce qu'un widget de l'accueil montre ; même liste que HomeKind du serveur. « new-scene » n'est jamais enregistré : c'est l'invitation à créer la première ambiance. */
export type HomeKind = 'mode' | 'scene' | 'favorite' | 'room' | 'weather' | 'value' | 'chart' | 'photo' | 'map' | 'today' | 'faults' | 'new-scene';

/** Ce qui se suit en entier : « tous, et les prochains ». */
export type HomeGroup = 'modes' | 'scenes' | 'favorites' | 'rooms';

/** Colonnes voulues sur quatre. L'écran peut étirer un widget pour ne laisser aucun vide. */
export type HomeSize = 1 | 2 | 4;

export interface HomeWidget {
  kind: HomeKind;
  size: HomeSize;
  /** L'ambiance, le favori ou la pièce. Absent pour une pièce : ce qui n'en a pas dans ce lieu. */
  id?: string | null;
  placeId?: string | null;
  deviceId?: string | null;
  metric?: string | null;
}

/** L'accueil composé. Null partout où il est attendu : celui d'origine. */
export interface HomeLayout {
  widgets: HomeWidget[];
  follows: HomeGroup[];
}

/** Ce que dit le liseré d'un widget. */
export type Nature = 'house' | 'thing' | 'room' | 'info';

/** Toujours dans cet ordre, sous l'accueil. Le nom est une clé, à traduire. */
export const natures: { code: Nature; name: string }[] = [
  { code: 'house', name: mark('Maison et ambiances') },
  { code: 'thing', name: mark('Appareils') },
  { code: 'room', name: mark('Pièces') },
  { code: 'info', name: mark('Informations') },
];

export const natureOf = (kind: HomeKind): Nature =>
  kind === 'mode' || kind === 'scene' || kind === 'new-scene' ? 'house' : kind === 'favorite' ? 'thing' : kind === 'room' ? 'room' : 'info';

/** Les couleurs à expliquer : celles que l'on voit, pas les autres. */
export const naturesIn = (widgets: HomeWidget[]) => natures.filter((one) => widgets.some((w) => natureOf(w.kind) === one.code));

/** Les tailles qui conviennent à une sorte ; mêmes règles que le serveur. */
export const sizesOf = (kind: HomeKind): HomeSize[] =>
  kind === 'mode' || kind === 'map' || kind === 'today' ? [2, 4] : kind === 'chart' ? [1, 2, 4] : [1, 2];

const groups: Partial<Record<HomeKind, HomeGroup>> = { mode: 'modes', scene: 'scenes', favorite: 'favorites', room: 'rooms' };
export const groupOf = (kind: HomeKind): HomeGroup | undefined => groups[kind];
export const allGroups: HomeGroup[] = ['modes', 'scenes', 'favorites', 'rooms'];

/** Ce qu'il montre, sans sa taille : deux widgets de même clé seraient le même. */
export const keyOfWidget = (w: HomeWidget): string => [w.kind, w.id ?? '', w.placeId ?? '', w.deviceId ?? '', w.metric ?? ''].join('/');

/** Au plus, comme HomeLayouts du serveur. */
export const maxWidgets = 48;

export type Offers = Record<HomeGroup, HomeWidget[]>;

/**
 * Ce que l'accueil montre, dans l'ordre : ce qui a été choisi et existe encore, puis ce qui est apparu depuis dans les
 * groupes suivis en entier. Sans choix, l'accueil d'origine : tout, puis ce qui s'est passé aujourd'hui.
 */
export function resolve(layout: HomeLayout | null, offers: Offers, exists: (widget: HomeWidget) => boolean): HomeWidget[] {
  if (!layout) return [...allGroups.flatMap((group) => offers[group]), { kind: 'today', size: 4 }];
  const kept = layout.widgets.filter(exists);
  const known = new Set(kept.map(keyOfWidget));
  return [...kept, ...allGroups.filter((g) => layout.follows.includes(g)).flatMap((g) => offers[g]).filter((w) => !known.has(keyOfWidget(w)))];
}

/** Pas plus que le nombre permis ; « aujourd'hui », à la fin de l'accueil d'origine, reste toujours. */
export function capped(widgets: HomeWidget[]): HomeWidget[] {
  if (widgets.length <= maxWidgets) return widgets;
  const today = widgets.findIndex((w) => w.kind === 'today');
  return today < maxWidgets ? widgets.slice(0, maxWidgets) : [...widgets.slice(0, maxWidgets - 1), widgets[today]];
}
