import type { DeviceElement } from './elements';
import type { Values } from './catalog';
import type { FaultSummary } from './faults';
import type { HouseMode } from './modes';

/** Ce qu'un widget montre ; même liste que WidgetKind du serveur. */
export type WidgetKind = 'clock' | 'weather' | 'troubles' | 'device' | 'place' | 'value' | 'chart' | 'photo' | 'button' | 'scene' | 'mode' | 'faults';

/** Colonnes occupées sur quatre : petit, large, toute la largeur. */
export type WidgetSize = 1 | 2 | 4;
export const widgetSizes: WidgetSize[] = [1, 2, 4];

/** Un widget, dans l'ordre de l'écran. Seuls les champs utiles à sa sorte sont remplis. */
export interface WallWidget {
  kind: WidgetKind;
  size: WidgetSize;
  deviceId?: string | null;
  placeId?: string | null;
  metric?: string | null;
  /** Pour un bouton : l'ordre, ou la sorte de l'ampoule. */
  type?: string | null;
  element?: string | null;
  /** Pour une photo : la toucher montre la caméra en direct. */
  live?: boolean;
  /** Pour une ambiance : laquelle. */
  sceneId?: string | null;
}

/** Ce qui se touche pour commander : seulement sur un écran qui le permet. */
export const isCommand = ({ kind }: { kind: WidgetKind }): boolean => ['button', 'scene', 'mode'].includes(kind);

/** Au plus, comme WallWidgets du serveur. */
export const MAX_WIDGETS = 24;

/** L'heure, la météo et « À voir » ne se mettent qu'une fois. */
export const onceOnly: WidgetKind[] = ['clock', 'weather', 'troubles'];

/** Ce que demande une sorte : un appareil, une mesure de cet appareil, un lieu. */
export const needsDevice = (kind: WidgetKind): boolean => ['device', 'value', 'chart', 'photo', 'button'].includes(kind);
export const needsMetric = (kind: WidgetKind): boolean => kind === 'value' || kind === 'chart';

/** La taille proposée d'abord pour chaque sorte. */
export const defaultSize: Record<WidgetKind, WidgetSize> = {
  clock: 2, weather: 1, troubles: 2, device: 1, place: 4, value: 1, chart: 2, photo: 2, button: 1, scene: 1, mode: 2, faults: 2,
};

/** Un bouton proposé : un ordre d'un appareil, ou une ampoule entière (sa sorte et son identifiant), comme un favori. */
export interface WallButtonChoice {
  deviceId: string;
  deviceName: string;
  placeId: string;
  type: string;
  element: string | null;
  name: string;
}

/** Un bouton tel que l'écran le montre ; « index » est le rang de son widget, ce que la tablette renvoie pour le toucher. */
export interface WallButtonView {
  index: number;
  deviceId: string;
  deviceName: string;
  placeId: string;
  online: boolean;
  contractAt: string | null;
  state: Values;
  type: string;
  elementId: string | null;
  element: DeviceElement | null;
}

/** Une ambiance telle que l'écran la montre. */
export interface WallSceneView {
  /** Le rang de son widget. */
  index: number;
  id: string;
  name: string;
  /** Une clé de « sceneIcons ». */
  icon: string;
  /** Pendant combien de temps encore elle peut être défaite. */
  backSeconds: number | null;
}

/** Le mode d'un lieu, tel que l'écran le montre. */
export interface WallModeView {
  /** Le rang de son widget. */
  index: number;
  placeId: string;
  placeName: string;
  mode: HouseMode;
}

/** Un écran mural, tel que la page « Écrans muraux » le montre. */
export interface WallScreen {
  id: string;
  name: string;
  /** Ceux de ses widgets. */
  placeIds: string[];
  commands: boolean;
  /** « 22:00 » ; null, comme nightTo : jamais de nuit. */
  nightFrom: string | null;
  nightTo: string | null;
  createdAt: string;
  linkedAt: string | null;
  lastSeenAt: string | null;
  /** Une tablette est reliée en ce moment. */
  linked: boolean;
  widgets: WallWidget[];
}

/** Les caméras que ces widgets montrent en direct. */
export const liveCameras = (widgets: WallWidget[]): string[] => widgets.filter((w) => w.live && w.deviceId).map((w) => w.deviceId!);

export interface WallSettings {
  name: string;
  commands: boolean;
  nightFrom: string | null;
  nightTo: string | null;
  widgets: WallWidget[];
}

/** Le code à scanner : montré une fois. */
export interface WallLink {
  code: string;
  expiresAt: string;
}

/** L'adresse que la tablette ouvre : le code reste après « # », il ne part jamais dans une demande au serveur. */
export const wallAddress = (code: string, origin = location.origin): string => `${origin}/wall#${code}`;

/** L'adresse de l'écran mural, sans code : celle à ouvrir sur une tablette pour l'installer. */
export const wallHome = (origin = location.origin): string => `${origin}/wall`;

/** La page tourne comme application installée sur l'écran d'accueil : sans barre, le plein écran est inutile. */
export const installed = (): boolean =>
  matchMedia('(display-mode: standalone), (display-mode: fullscreen)').matches || (navigator as { standalone?: boolean }).standalone === true;

/** Un iPad ou un iPhone ; un iPad récent se présente comme un Mac, mais tactile. */
export const apple = (): boolean =>
  /iPad|iPhone|iPod/.test(navigator.userAgent) || (navigator.userAgent.includes('Macintosh') && navigator.maxTouchPoints > 1);

/** Ce que montre l'écran : « GET /api/wall ». */
export interface WallView {
  name: string;
  places: { id: string; name: string; placed: boolean }[];
  commands: boolean;
  nightFrom: string | null;
  nightTo: string | null;
  devices: WallDevice[];
  alerts: { id: string; ruleName: string; deviceName: string; placeId: string; openedAt: string }[];
  widgets: WallWidgetView[];
  buttons: WallButtonView[];
  /** Sans celles qui n'existent plus. */
  scenes: WallSceneView[];
  /** Sans les lieux qui ne se servent plus des modes. */
  modes: WallModeView[];
}

/** Un widget tel que la tablette le reçoit : « index » sert à lire sa courbe ou sa photo. */
export interface WallWidgetView {
  index: number;
  kind: WidgetKind;
  size: WidgetSize;
  deviceId: string | null;
  placeId: string | null;
  metric: string | null;
  /** Pour une photo : l'heure de la dernière ; null s'il n'y en a pas. */
  photoAt: string | null;
  /** Pour une photo : quelqu'un est passé il y a moins d'une minute. */
  passedAt: string | null;
  /** Pour une photo : le direct est permis, sur la caméra et sur cet écran. */
  live: boolean;
  /** Pour « Matériel en défaut ». */
  faults: FaultSummary | null;
}

export interface WallDevice {
  id: string;
  name: string;
  placeId: string;
  online: boolean;
  lastSeenAt: string | null;
  values: { metric: string; value: number; at: string }[];
}

/** « GET /api/wall/weather » : le temps du premier lieu placé, à l'heure de l'endroit. */
export interface WallWeather {
  now: { code: number | null; temperature: number | null } | null;
  days: { day: string; code: number | null; min: number | null; max: number | null }[];
}

const minutes = (time: string): number => {
  const [hours, mins] = time.split(':').map(Number);
  return hours * 60 + mins;
};

/** La nuit peut passer minuit : de 22:00 à 07:00. Sans heures, jamais. Même règle que WallRules.IsNight du serveur. */
export function isNight(now: Date, from: string | null, to: string | null): boolean {
  if (!from || !to) return false;
  const at = now.getHours() * 60 + now.getMinutes();
  const start = minutes(from);
  const end = minutes(to);
  return start < end ? at >= start && at < end : at >= start || at < end;
}

/** L'icône Bootstrap d'un code météo de l'OMM, celui que donne Open-Meteo. */
export function weatherIcon(code: number | null | undefined): string {
  if (code === null || code === undefined) return 'bi-cloud';
  if (code === 0) return 'bi-sun';
  if (code <= 2) return 'bi-cloud-sun';
  if (code === 3) return 'bi-clouds';
  if (code === 45 || code === 48) return 'bi-cloud-fog2';
  if (code >= 51 && code <= 57) return 'bi-cloud-drizzle';
  if ((code >= 61 && code <= 67) || (code >= 80 && code <= 82)) return 'bi-cloud-rain';
  if ((code >= 71 && code <= 77) || code === 85 || code === 86) return 'bi-cloud-snow';
  if (code >= 95) return 'bi-cloud-lightning-rain';
  return 'bi-cloud';
}
