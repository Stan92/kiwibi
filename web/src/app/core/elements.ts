import { Category, Order, OrderParameter, Values, valueText, withUnit } from './catalog';
import { locale } from './locale';
import { mark, t } from './translation';

/** Une sorte d'objet qu'une carte porte derrière elle : les ampoules d'une passerelle. Ses ordres ont leur code court. */
export interface ElementKind {
  kind: string;
  name: string;
  group: string | null;
  orders: Order[];
  /** Ce que ses éléments annoncent sans qu'on puisse le régler, dans l'ordre d'affichage. */
  states?: ElementState[];
  /** Pour son icône. Absente : celle d'une ampoule si la sorte s'allume, sinon une icône neutre. */
  category?: string | null;
}

/** Un état décrit par la carte : « Ouverte », « Pile 85 % ». Rien ici ne connaît les portes ni les piles. */
export interface ElementState {
  code: string;
  name: string;
  kind: OrderParameter['kind'];
  unit: string | null;
  choices: OrderParameter['choices'];
  /** Pour un oui ou non : « on » est un problème à montrer, « off » ne se montre pas. */
  alert: boolean;
}

/** Un objet derrière une carte, tel qu'elle l'annonce. */
export interface DeviceElement {
  /** Stable : c'est lui que Kiwibi renvoie dans les ordres. */
  id: string;
  kind: string;
  /** Vide si l'élément n'a pas de nom. */
  name: string;
  /** Null : la carte ne le sait pas encore. */
  reachable: boolean | null;
  /** Les réglages en vigueur, par code court d'ordre. Null : pas encore connus. */
  state: Values | null;
  /** Les ordres qu'il comprend. Null : tous ceux de sa sorte. */
  orders: string[] | null;
}

/** Dans les données d'un ordre, et dans le journal : l'identifiant de l'élément visé. */
export const elementKey = 'element';

/** À la place d'un identifiant, dans une commande préparée d'avance : tous les éléments de la sorte, au moment du départ. */
export const everyElement = '*';

/** « Toutes les ampoules ». Même règle que le serveur. */
export function allName(kind: ElementKind | undefined): string {
  if (kind?.kind === 'light') return t('Toutes les ampoules');
  return kind ? t("{{group}} : l'ensemble", { group: kind.group || kind.name }) : t('Tous les éléments');
}

/** Le vocabulaire commun des ampoules, celui du plan des éléments. Un autre ordre de la sorte s'affiche comme les autres. */
export const lightCodes = { on: 'on', brightness: 'brightness', white: 'white', color: 'color', name: 'name', remove: 'remove' };

/** Ce que l'assistant peut lire des éléments : leurs noms (ouverts d'office) et leurs états (fermés d'office). */
export const aiKeys = { names: 'elements#names', states: 'elements#states' };

/** « Noms des ampoules », pour une case de « Ce que l'assistant peut lire ». */
export function aiKeyName(key: string, kinds: ElementKind[]): string | null {
  const what = kinds.length === 1 ? `${kinds[0].name.toLowerCase()}s` : t('éléments');
  if (key === aiKeys.names) return t('Noms des {{what}}', { what });
  return key === aiKeys.states ? t('États des {{what}}', { what }) : null;
}

/** « light.on » : l'ordre « on » d'un élément de la sorte « light ». */
export const orderCode = (kind: string, code: string): string => `${kind}.${code}`;

/** La sorte et le code court, si cet ordre vise un élément. */
export function split(type: string): { kind: string; code: string } | null {
  const [kind, code, ...rest] = type.split('.');
  return code && !rest.length ? { kind, code } : null;
}

/** Un ordre que cet élément comprend. */
export const allows = (element: DeviceElement, code: string): boolean => !element.orders || element.orders.includes(code);

/** Son nom, ou, sans nom, sa sorte et la fin de son identifiant : « Ampoule cd12 ». Même règle que le serveur. */
export const label = (element: DeviceElement, kindName: string): string =>
  element.name || `${kindName} ${element.id.slice(-4)}`;

/** « Salon », pour un ordre ou un événement qui vise un élément. Null s'il n'en vise aucun. */
export function targetOf(data: Values, elements: DeviceElement[], kinds: ElementKind[]): string | null {
  const id = data[elementKey];
  if (!id) return null;
  const element = elements.find((e) => e.id === id);
  const kind = kinds.find((k) => k.kind === element?.kind) ?? kinds[0];
  return element ? label(element, kind?.name ?? '') : `${kind?.name ?? ''} ${id.slice(-4)}`.trim();
}

/** Les états décrits par la carte, en mots, et à part ceux qui sont un problème. Ce qu'elle n'a pas dit est omis. */
export function stateWords(kind: ElementKind, state: Values | null): { words: string[]; alerts: string[] } {
  const words: string[] = [];
  const alerts: string[] = [];
  for (const { code, name, kind: sort, unit, choices, alert } of kind.states ?? []) {
    const value = state?.[code];
    if (!value) continue;
    if (sort === 'switch' && alert) {
      if (value === 'on') alerts.push(name);
    } else if (sort === 'switch') words.push(t('{{name}} : {{value}}', { name, value: value === 'on' ? t('oui') : t('non') }));
    // Un choix se comprend seul : « Ouverte ».
    else if (sort === 'choice') words.push(choices.find((c) => c.code === value)?.name ?? value);
    else words.push(`${name} ${sort === 'number' && Number.isFinite(+value) ? withUnit((+value).toLocaleString(locale()), unit) : value}`);
  }
  return { words, alerts };
}

/** Vrai pour une sorte qui s'allume : elle a le rond de couleur d'une ampoule. */
export const isLamp = (kind: ElementKind): boolean => kind.orders.some((o) => o.code === lightCodes.on);

/** L'icône d'une sorte : celle de sa catégorie. Une ampoule garde la sienne, pleine quand elle éclaire. */
export function iconOf(kind: ElementKind, categories: Category[], lit = false): string {
  // Une prise s'allume aussi, mais n'est pas une ampoule : sa catégorie le dit.
  if (isLamp(kind) && (!kind.category || kind.category === 'light')) return lit ? 'bi-lightbulb-fill' : 'bi-lightbulb';
  return categories.find((c) => c.code === kind.category)?.icon ?? 'bi-cpu';
}

/** Allumée : le seul cas où l'ampoule éclaire. Sans « on » annoncé, on n'en sait rien. */
export const isOn = (state: Values | null): boolean => state?.[lightCodes.on] === 'on';

/** Blanc ou couleur : un seul des deux est en vigueur. Null : la carte ne l'a pas dit. */
export function modeOf(state: Values | null): 'white' | 'color' | null {
  if (state?.[lightCodes.color]) return 'color';
  return state?.[lightCodes.white] ? 'white' : null;
}

/** « 2 allumées sur 4 ». Vide si la sorte n'a pas d'ordre « on ». */
export function countText(kind: ElementKind, elements: DeviceElement[]): string {
  const on = kind.orders.find((o) => o.code === lightCodes.on);
  if (!on || !elements.length) return '';
  const count = elements.filter((e) => isOn(e.state)).length;
  const word = on.name.toLowerCase();
  return t('{{count}} {{word}} sur {{total}}', { count, word: count > 1 ? `${word}s` : word, total: elements.length });
}

// Couleurs. Une couleur s'écrit « ff8800 » : six chiffres hexadécimaux, en minuscules, sans « # ».

const channels = (hex: string): number[] => [0, 2, 4].map((i) => parseInt(hex.slice(i, i + 2), 16) || 0);
const hexOf = (rgb: number[]): string => rgb.map((c) => Math.round(Math.min(255, Math.max(0, c))).toString(16).padStart(2, '0')).join('');

/** Une couleur lue dans un champ du navigateur (« #FF8800 »), dans la forme de Kiwibi. Null si elle ne se lit pas. */
export function readColor(value: string): string | null {
  const hex = value.replace(/^#/, '').toLowerCase();
  return /^[0-9a-f]{6}$/.test(hex) ? hex : null;
}

/**
 * La même teinte, à pleine intensité : l'ampoule ne garde que la teinte, c'est la luminosité qui règle l'intensité.
 * Un bordeaux devient donc un rouge vif ; le noir, sans teinte, devient blanc.
 */
export function fullIntensity(hex: string): string {
  const rgb = channels(hex);
  const top = Math.max(...rgb);
  return top === 0 ? 'ffffff' : hexOf(rgb.map((c) => (c * 255) / top));
}

/** La couleur d'un blanc, d'après sa température (en kelvins) : orangée s'il est chaud, bleutée s'il est froid. */
export function kelvinColor(kelvin: number): string {
  // Approximation de Tanner Helland, juste à quelques pour cent près entre 1 000 et 40 000 K.
  const t = Math.min(40000, Math.max(1000, kelvin)) / 100;
  const red = t <= 66 ? 255 : 329.698727446 * (t - 60) ** -0.1332047592;
  const green = t <= 66 ? 99.4708025861 * Math.log(t) - 161.1195681661 : 288.1221695283 * (t - 60) ** -0.0755148492;
  const blue = t >= 66 ? 255 : t <= 19 ? 0 : 138.5177312231 * Math.log(t - 10) - 305.0447927307;
  return hexOf([red, green, blue]);
}

/** La couleur que l'ampoule donne en ce moment. Null si elle est éteinte, ou si on ne la connaît pas. */
export function lightOf(state: Values | null): string | null {
  if (!isOn(state)) return null;
  switch (modeOf(state)) {
    case 'color':
      return readColor(state![lightCodes.color]);
    case 'white':
      return kelvinColor(Number(state![lightCodes.white]));
    default:
      // Allumée, sans plus de détail : un blanc neutre.
      return kelvinColor(4000);
  }
}

/** Vrai si un texte sombre se lit mieux qu'un texte clair sur cette couleur. */
export function isLight(hex: string): boolean {
  const [r, g, b] = channels(hex).map((c) => {
    const s = c / 255;
    return s <= 0.03928 ? s / 12.92 : ((s + 0.055) / 1.055) ** 2.4;
  });
  return 0.2126 * r + 0.7152 * g + 0.0722 * b > 0.179;
}

/** Les teintes proposées d'un clic (noms traduits à l'affichage) ; les autres se choisissent avec le sélecteur du navigateur. */
export const swatches = [
  { name: mark('Orange'), color: 'ff8800' },
  { name: mark('Rouge'), color: 'ff2d20' },
  { name: mark('Jaune'), color: 'ffd60a' },
  { name: mark('Vert'), color: '30d158' },
  { name: mark('Bleu'), color: '0a84ff' },
  { name: mark('Violet'), color: 'bf5af2' },
];

/**
 * Un élément tel qu'une petite carte le montre (favori, écran mural) : son nom, son état en mots, et pour une ampoule sa
 * couleur et l'ordre de son interrupteur (son code complet, « light.on »), s'il existe.
 */
export function bulbOf(kind: ElementKind, element: DeviceElement) {
  const name = label(element, kind.name);
  const on = kind.orders.find((o) => o.code === lightCodes.on);
  const brightness = kind.orders.find((o) => o.code === lightCodes.brightness)?.parameters[0];
  const state = element.state ?? {};
  const words = state[lightCodes.on] ? [isOn(state) ? on?.name ?? t('Allumée') : t('Éteinte')] : [];
  if (brightness && state[lightCodes.brightness]) words.push(valueText(brightness, state[lightCodes.brightness]));
  const described = stateWords(kind, state);
  words.push(...described.words);
  if (!words.length && !described.alerts.length) words.push(t('État pas encore connu'));
  return {
    name, light: lightOf(state), lit: isOn(state), lost: element.reachable === false,
    text: element.reachable === false ? t('Injoignable') : words.join(' · '),
    alerts: element.reachable === false ? [] : described.alerts,
    on: on ? { ...on, code: orderCode(kind.kind, on.code) } : null,
  };
}
