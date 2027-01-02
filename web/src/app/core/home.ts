import { FirstSteps } from '../pages/dashboard/first-steps';
import { Alert, Comparison } from './alerts';
import { DeviceElement } from './elements';
import { FaultSummary } from './faults';
import { HomeLayout } from './home-layout';
import { DeviceKind } from './models';

/** Ce qui demande de l'attention. Tout est vide : tout va bien. */
export interface Watch {
  alerts: Alert[];
  /** Muets depuis plus d'une heure, et cités par aucune alerte. */
  offline: { id: string; name: string; placeId: string; roomId: string | null; lastSeenAt: string }[];
  /** Faibles, ou bientôt vides : « hours » dit alors dans combien d'heures. */
  batteries: { deviceId: string; name: string; placeId: string; percent: number; hours?: number | null }[];
  /** Ceux que Kiwibi a suspendus de lui-même. */
  scenarios: { id: string; name: string; reason: string }[];
}

export interface Reading {
  metric: string;
  value: number;
  at: string;
}

/** Un appareil qui s'allume, ou un objet derrière une carte. */
export interface ThingInRoom {
  deviceId: string;
  name: string;
  kind: DeviceKind;
  online: boolean;
  contractAt: string | null;
  /** L'appareil lui-même s'allume et s'éteint. */
  switches: boolean;
  /** Pour un appareil : allumé ou non. Null : la carte ne l'a pas dit. */
  on: boolean | null;
  element: DeviceElement | null;
  /** La dernière chose qu'un détecteur ou une caméra a annoncée. */
  last?: { signal: string; at: string } | null;
}

export interface RoomCard {
  placeId: string;
  /** Null : ce qui n'a pas de pièce dans ce lieu. */
  roomId: string | null;
  readings: Reading[];
  things: ThingInRoom[];
  /** Combien d'autres y sont rangés, sans être montrés. */
  others: number;
  offline: number;
  /** Les lumières qui s'y commandent, et celles que l'on pourrait éteindre maintenant. */
  lights: number;
  lit: number;
}

/** Une mesure hors de ses valeurs habituelles en ce moment. Pas forcément un problème. */
export interface Unusual {
  id: string;
  deviceId: string;
  deviceName: string;
  placeId: string;
  roomId: string | null;
  metric: string;
  side: Comparison;
  value: number;
  /** Ce qui est habituel à cette heure. */
  low: number;
  high: number;
  /** Le seuil à proposer pour être prévenu. */
  notice: number;
  since: string;
}

/** Un appareil dont un widget montre une mesure, ou la dernière photo. */
export interface HomeDevice {
  id: string;
  name: string;
  placeId: string;
  online: boolean;
  contractAt: string | null;
  latest: Reading[];
  /** Null s'il n'y a pas de photo, ou si aucun widget ne la montre. */
  photoId?: string | null;
  photoAt?: string | null;
}

export interface Home {
  /** Les cartes qui devraient répondre, et parmi elles celles qui répondent. */
  expected: number;
  answering: number;
  watch: Watch;
  rooms: RoomCard[];
  /** Coupures et commandes sans succès, depuis 24 heures. */
  /** Les pannes en cours, et celles finies depuis 24 heures. */
  problems: number;
  /** Le matériel en défaut en ce moment. */
  faults: FaultSummary;
  /** Trois au plus, le plus loin de l'habitude d'abord. */
  unusual: Unusual[];
  /** Tant qu'aucune carte du compte n'a été vue, pour qui peut la brancher. */
  firstSteps: FirstSteps | null;
  /** L'accueil que la personne s'est composé ; null : celui d'origine. */
  layout?: HomeLayout | null;
  /** Les appareils que ses widgets montrent. */
  devices?: HomeDevice[] | null;
}
