import { mark } from './translation';
import type { Language } from './language';
// Ce que l'API renvoie. Les noms sont ceux du serveur.

import type { DeviceElement } from './elements';

export type Role = 'superAdministrator' | 'administrator' | 'user';

/** Des clés : à traduire en les affichant (« | translate » ou t()). */
export const roleNames: Record<Role, string> = {
  superAdministrator: mark('Super administrateur'),
  administrator: mark('Administrateur'),
  user: mark('Utilisateur'),
};

/** De quoi montrer quelqu'un : son nom, et sa photo s'il y en a une. */
export interface Person {
  id: string;
  displayName: string;
  /** Quand la photo a été choisie. */
  avatarAt: string | null;
}

export interface Profile extends Person {
  email: string;
  accountName: string;
  role: Role;
  twoFactorEnabled: boolean;
  /** Null tant que la personne n'a rien choisi. */
  language: Language | null;
  /** Une session d'assistance : ce que le client a permis, et jusqu'à quand. */
  assistance?: AssistanceProfile | null;
  /** Un vrai client, le compte des démonstrations, ou un espace du bac à sable. */
  kind?: AccountKind;
  /** Un espace du bac à sable : quand il sera effacé. */
  expiresAt?: string | null;
  /** Un espace du bac à sable : où revient le visiteur qui l'efface. */
  sandboxUrl?: string | null;
}

export type AccountKind = 'customer' | 'demo' | 'sandbox';

export interface AssistanceProfile {
  operator: string;
  endsAt: string;
  photos: boolean;
  changes: boolean;
}

export interface SignIn {
  twoFactorRequired: boolean;
  accessToken: string | null;
  expiresAt: string | null;
}

export interface Position {
  latitude: number;
  longitude: number;
}

export interface Place {
  id: string;
  name: string;
  position: Position | null;
  /** Combien d'appareils, dont combien hors ligne. */
  devices: number;
  offline: number;
}

/** Une page d'une liste. « number » commence à 1, « total » compte toutes les pages. */
export interface Page<T> {
  items: T[];
  total: number;
  number: number;
  size: number;
}

export interface Latest {
  metric: string;
  value: number;
  at: string;
}

/** Voir « Device.kind ». « color » est une clé de $kinds (_colors.scss). */
export interface DeviceKind {
  category: string;
  icon: string;
  color: string;
}

export interface Device {
  id: string;
  name: string;
  /** Sa catégorie, si un administrateur l'a choisie. Celle que la carte annonce l'emporte : voir « kind ». */
  category: string | null;
  /** Ce que l'écran en montre : sa catégorie effective, son icône, la couleur de sa vignette. Calculé par le serveur. */
  kind: DeviceKind;
  /** Faux si aucune carte ne peut se connecter sous ce nom : il lui faut une nouvelle clé. */
  linked: boolean;
  /** Un capteur du commerce : rien à lui envoyer, et il se tait entre deux messages. */
  bought?: boolean;
  /** Une machine Modbus, lue par un boîtier : rien à lui envoyer, et sa clé ne se montre pas. */
  machine?: boolean;
  placeId: string;
  position: Position | null;
  online: boolean;
  lastSeenAt: string | null;
  version: string | null;
  /** Le SDK de Kiwibi qu'utilise son programme, s'il le dit. */
  sdk: string | null;
  capabilities: string[];
  state: Record<string, string>;
  latest: Latest[];
  /** Non nul si la carte s'est décrite elle-même ; change avec son contrat. */
  contractAt: string | null;
  /** Faux : l'assistant ne le voit pas. */
  forAssistant: boolean;
  /** L'empreinte des descriptions de sa carte que l'assistant peut lire. */
  aboutAccepted: string | null;
  /** Ce qui ne va à aucun service d'IA. */
  closed: string[];
  /** Les descriptions écrites dans Kiwibi, à la place de celles de la carte ; `card` : celle qu'avait la carte alors. */
  abouts: Record<string, { text: string; card: string | null }>;
  /** Les objets que sa carte porte derrière elle : les ampoules d'une passerelle. */
  elements: DeviceElement[];
  /** Sa pièce, dans son lieu. Null : pas encore rangé. */
  roomId: string | null;
  /** Sa carte vient d'être remplacée, et personne n'a encore refermé le résultat. */
  replacing: boolean;
  /** Celles des objets qui ne sont pas dans la pièce de leur carte. */
  elementRooms: { element: string; roomId: string }[];
  /** Dans la liste des appareils : l'objet que cette ligne montre à la place de sa carte, rangé dans une autre pièce qu'elle. */
  row: string | null;
}

/** Un objet derrière une carte : il n'a pas d'autre position qu'elle. */
export interface MapObject {
  id: string;
  name: string;
  kind: DeviceKind;
  roomId: string | null;
}

/** Ce que la carte et sa liste montrent d'un appareil, et rien de plus : un compte peut en avoir des milliers. */
export interface MapDevice {
  id: string;
  name: string;
  kind: DeviceKind;
  placeId: string;
  roomId: string | null;
  position: Position | null;
  online: boolean;
  /** Seulement s'il est hors ligne. */
  lastSeenAt: string | null;
  /** Sa mesure la plus parlante. */
  value: Latest | null;
  objects: MapObject[];
}

export interface User extends Person {
  email: string;
  role: Role;
  places: string[];
  hasOtherPlaces: boolean;
  invited: boolean;
  canEdit: boolean;
  canDelete: boolean;
}

/** Le jeton est vide si la personne avait déjà un accès. */
export interface InvitationLink {
  userId: string;
  token: string | null;
  expiresAt: string | null;
  /** Déjà parti par e-mail. Sinon, il faut le transmettre soi-même. */
  sent: boolean;
}

/** Les compteurs suivent le lieu et la recherche, pas le filtre d'état. */
export interface DeviceList {
  page: Page<Device>;
  online: number;
  offline: number;
  /** Pour chaque appareil de la page qui n'est pas en ligne : la cause la plus probable, en quelques mots. */
  causes: Record<string, string>;
}

export interface DeviceCommand {
  id: string;
  type: string;
  data: Record<string, string>;
  status: 'pending' | 'sent' | 'done' | 'failed' | 'expired';
  error: string | null;
  createdAt: string;
  expiresAt: string;
  repliedAt: string | null;
  /** Qui a donné l'ordre ; null si cette personne a été retirée depuis. */
  author: Person | null;
  /** Partie d'une programmation, au nom de cette personne. */
  scheduled: boolean;
  /** Pour une durée : Kiwibi remettra ensuite la valeur d'avant. */
  minutes: number | null;
  /** Elle a remis la valeur d'avant, à la fin d'une durée. */
  ending: boolean;
}

export interface DeviceEvent {
  id: string;
  deviceId: string;
  deviceName: string;
  placeId: string;
  type: 'online' | 'offline' | 'commandDone' | 'commandFailed' | 'commandExpired' | 'reported' | 'liveWatched' | 'cardReplaced' | 'watchPaused' | 'watchResumed';
  /** Pour « reported » : l'événement du catalogue. */
  signal: string | null;
  data: Record<string, string>;
  at: string;
}

/** Une photo sans son image, qui est lue à part. */
export interface Photo {
  id: string;
  /** L'événement du catalogue à l'origine de la photo. */
  signal: string | null;
  data: Record<string, string>;
  at: string;
}

export interface DeviceKey {
  deviceId: string;
  key: string;
  /** Adresse, accès et certificat en un seul texte ; null si le serveur n'a pas d'adresse à donner aux cartes. */
  connection: string | null;
}
