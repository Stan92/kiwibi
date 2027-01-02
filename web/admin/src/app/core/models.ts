import type { AnnouncementKind } from '@kiwibi/core/announcements';
import type { Order, Signal } from '@kiwibi/core/catalog';
import { Role } from '@kiwibi/core/models';
import type { HelpContext, HelpMessage, HelpState, HelpSubject } from '@kiwibi/core/help';
import type { Language } from '@kiwibi/core/language';
import { dateTime } from '@kiwibi/core/format';
import { mark, t } from '@kiwibi/core/translation';

export type OperatorRole = 'superAdministrator' | 'administrator';

/** Des clés : à traduire en les affichant (« | translate » ou t()). */
export const roleNames: Record<OperatorRole, string> = {
  superAdministrator: mark('Super administrateur'),
  administrator: mark('Administrateur'),
};

export interface Me {
  id: string;
  displayName: string;
  email: string;
  role: OperatorRole;
  twoFactorEnabled: boolean;
  recoveryCodesLeft: number;
  /** « fr », « en » ; null : pas encore choisie. */
  language: Language | null;
  /** Reçoit un e-mail quand un client écrit au support. */
  helpMails: boolean;
  /** Reçoit, s'il est super administrateur, les e-mails d'« État du service ». */
  serviceMails: boolean;
}

/** « done » : connecté ; « two-factor » : second code ; « setup » : double authentification à régler. */
export interface SignInStep {
  next: 'done' | 'two-factor' | 'setup';
  ticket: string | null;
}

export interface SetupView {
  key: string;
  uri: string;
  ticket: string | null;
}

export interface OperatorView {
  id: string;
  displayName: string;
  email: string;
  role: OperatorRole;
  twoFactorEnabled: boolean;
  pending: boolean;
  createdAt: string;
  lastSignInAt: string | null;
  you: boolean;
}

export interface ActionView {
  at: string;
  operator: string;
  kind: string;
  target: string | null;
  detail: string | null;
  address: string | null;
}

export interface AccountRow {
  id: string;
  name: string;
  /** L'adresse de son super administrateur. */
  owner: string | null;
  createdAt: string;
  suspendedAt: string | null;
  places: number;
  users: number;
  devices: number;
  online: number;
  lastActivityAt: string | null;
  /** Ses appels à un service d'IA depuis le début du mois. */
  aiCalls: number;
  /** La première connexion d'une de ses cartes. */
  firstCardAt: string | null;
  /** Sans carte vue : la première étape qui manque. */
  missing: FirstStep | null;
  /** Le texte de sa note interne épinglée. */
  pinned: string | null;
  /** Un vrai client, le compte des démonstrations, ou un espace du bac à sable. */
  kind: AccountKind;
  /** Un espace du bac à sable : quand il sera effacé. */
  expiresAt: string | null;
}

/** Mêmes codes que Kiwibi.Core. */
export type AccountKind = 'customer' | 'demo' | 'sandbox';

/** Les étapes du premier branchement, dans l'ordre (mêmes noms que Kiwibi.Core). */
export type FirstStep = 'place' | 'device' | 'link';

const missingNames: Record<FirstStep, string> = {
  place: mark('Pas de lieu'),
  device: mark("Pas d'appareil"),
  link: mark('Appareil jamais connecté'),
};

/** « Fait le … », ou l'étape où le compte s'est arrêté. */
export const firstStepText = (a: AccountRow): string =>
  a.firstCardAt ? t('Fait le {{date}}', { date: dateTime(a.firstCardAt) }) : t(missingNames[a.missing ?? 'place']);

/** L'ordre de la liste des comptes ; « welcome » ne garde que ceux à accompagner. */
export type AccountOrder = 'recent' | 'online' | 'ai' | 'welcome';

export interface MemberRow {
  id: string;
  name: string;
  email: string | null;
  role: Role;
  twoFactor: boolean;
  invited: boolean;
  confirmed: boolean;
  createdAt: string;
  firstSignInAt: string | null;
  lastSignInAt: string | null;
}

/** Un lieu n'a pas de nom ici : seulement son numéro, dans l'ordre de création. */
export interface PlaceRow {
  number: number;
  latitude: number | null;
  longitude: number | null;
  devices: number;
}

export interface DeviceRow {
  id: string;
  place: number;
  model: string | null;
  maker: string | null;
  category: string | null;
  version: string | null;
  sdk: string | null;
  online: boolean;
  linked: boolean;
  createdAt: string;
  firstSeenAt: string | null;
  lastSeenAt: string | null;
  /** Pas en ligne : la cause la plus probable, comme le client la voit sur la fiche de l'appareil. */
  offline: { name: string; explanation: string; refused: number } | null;
  /** Sa puce et ce qui a compilé son programme (SDK 0.11.0 et suivants). Le client ne le voit pas. */
  hardware: { chip: string | null; revision: string | null; cores: number | null; flashMb: number | null; idf: string | null; built: string | null } | null;
  /** Les marques et modèles des capteurs derrière elle, et combien. Le client ne les voit pas. */
  sensors: { maker: string | null; model: string | null; count: number }[];
}

/** L'en-tête de la fiche ; ses utilisateurs, appareils, lieux et demandes se lisent page par page. */
/** Un lieu sur la carte : jamais son nom, son numéro dans le compte. */
export interface MapPlace {
  accountId: string;
  account: string;
  suspended: boolean;
  number: number;
  latitude: number;
  longitude: number;
  devices: number;
}

export interface MapView {
  tileUrl: string;
  attribution: string;
  places: MapPlace[];
  /** Tous les lieux, placés ou non. */
  total: number;
}

export interface AccountDetail {
  account: AccountRow;
  /** Le nombre de demandes faites pour ce compte. */
  requests: number;
  /** Ses appareils à la corbeille. */
  inTrash: number;
  webhooks: number;
  webhooksFailing: number;
  /** L'envoi de l'e-mail d'aide, s'il est parti. */
  helpMailAt: string | null;
  /** Ses notes internes. */
  notes: number;
}

export type NoteKind = 'call' | 'email' | 'remark' | 'todo';

export const noteKinds: readonly { code: NoteKind; name: string; icon: string }[] = [
  { code: 'call', name: mark('Appel'), icon: 'bi-telephone' },
  { code: 'email', name: mark('E-mail'), icon: 'bi-envelope' },
  { code: 'remark', name: mark('Remarque'), icon: 'bi-chat-left-text' },
  { code: 'todo', name: mark('À faire'), icon: 'bi-check2-square' },
];

/** Une note interne sur un compte, jamais vue du client. */
export interface NoteRow {
  id: string;
  kind: NoteKind;
  text: string;
  pinned: boolean;
  /** « 2026-12-24 » : le jour du rappel d'une note « À faire ». */
  remindOn: string | null;
  done: boolean;
  author: string;
  /** Écrite par soi : seul son auteur la modifie. */
  mine: boolean;
  canDelete: boolean;
  createdAt: string;
  editedAt: string | null;
}

/** Un rappel échu de celui qui lit. */
export interface ReminderRow {
  id: string;
  accountId: string;
  account: string;
  text: string;
  remindOn: string;
}

/** La même limite que le serveur. */
export const noteMaxText = 2000;

export type SupportKind = 'suspend' | 'resume' | 'disableTwoFactor' | 'invitation' | 'passwordLink' | 'delete' | 'askAssistance'
  | 'helpReply' | 'helpClose' | 'resetDemo';
export type SupportOutcome = 'done' | 'refused' | 'failed';

/** Une action demandée à Kiwibi, qui l'exécute dans les secondes qui suivent. */
export interface RequestView {
  id: string;
  at: string;
  kind: SupportKind;
  /** L'adresse de la personne visée. */
  user: string | null;
  reason: string | null;
  operator: string;
  doneAt: string | null;
  outcome: SupportOutcome | null;
  error: string | null;
}

/** Des clés : à traduire en les affichant. */
export const supportNames: Record<SupportKind, string> = {
  suspend: mark('Suspension du compte'),
  resume: mark('Rétablissement du compte'),
  disableTwoFactor: mark('Double authentification désactivée'),
  invitation: mark('Invitation renvoyée'),
  passwordLink: mark('Lien « mot de passe oublié »'),
  delete: mark('Suppression du compte'),
  askAssistance: mark("Demande d'accès d'assistance"),
  helpReply: mark("Réponse à une demande d'aide"),
  helpClose: mark("Demande d'aide fermée"),
  resetDemo: mark('Remise à zéro de la démonstration'),
};

export interface Figures {
  accounts: number;
  suspended: number;
  newThisMonth: number;
  devices: number;
  online: number;
  aiCalls: number;
  /** Les comptes « à accompagner ». */
  toWelcome: number;
}

export interface Options {
  mail: boolean;
  grafanaUrl: string | null;
}

/** Ce que dit chaque ligne du journal (des clés, à traduire en les affichant). Un code inconnu s'affiche tel quel. */
export const actionNames: Record<string, string> = {
  'sign-in': mark('@action-sign-in'),
  'sign-in-refused': mark('Connexion refusée'),
  'sign-out': mark('Déconnexion'),
  'link-created': mark("Lien d'accès créé sur le serveur"),
  'password-set': mark('Mot de passe choisi'),
  'two-factor-enabled': mark('Double authentification activée'),
  'two-factor-disabled': mark('Double authentification désactivée'),
  'password-link-sent': mark('Lien « mot de passe oublié » envoyé'),
  'operator-invited': mark('Collaborateur invité'),
  'invitation-resent': mark('Invitation renvoyée'),
  'operator-role-changed': mark("Rôle d'un collaborateur changé"),
  'operator-two-factor-reset': mark("Double authentification d'un collaborateur réinitialisée"),
  'operator-removed': mark('Collaborateur retiré'),
  'account-opened': mark("Fiche d'un compte ouverte"),
  'map-opened': mark('Carte des clients ouverte'),
  'search-opened': mark('Résultat de recherche ouvert'),
  'catalog-added': mark('Ajouté au catalogue'),
  'catalog-changed': mark('Catalogue modifié'),
  'catalog-removed': mark('Retiré du catalogue'),
  'compatible-checked': mark("Liste d'appareils compatibles cherchée"),
  'compatible-found': mark("Nouvelle liste d'appareils compatibles"),
  'compatible-served': mark("Liste d'appareils compatibles mise en service"),
  'compatible-ignored': mark("Liste d'appareils compatibles ignorée"),
  'compatible-restored': mark("Ancienne liste d'appareils compatibles remise"),
  'announcement-added': mark('Annonce publiée'),
  'announcement-changed': mark('Annonce modifiée'),
  'announcement-ended': mark('Annonce terminée'),
  'need-handled': mark('Question marquée traitée'),
  'ai-key-set': mark("Clé d'IA enregistrée"),
  'ai-key-removed': mark("Clé d'IA retirée"),
  'ai-limit-changed': mark("Plafond de l'assistant changé"),
  'fleet-thresholds-changed': mark("Seuils de l'état du parc changés"),
  'welcome-delay-changed': mark("Délai de l'accueil des nouveaux comptes changé"),
  'sandbox-limits-changed': mark('Limites du bac à sable changées'),
  'status-rules-changed': mark("Seuils de la page d'état changés"),
  'assistant-question': mark("Question à l'assistant"),
  'need-reopened': mark('Question rouverte'),
  'support-suspend': mark('Suspension demandée'),
  'support-resume': mark('Rétablissement demandé'),
  'support-disable-two-factor': mark("Désactivation de la double authentification d'un client demandée"),
  'support-invitation': mark("Invitation d'un client renvoyée"),
  'support-password-link': mark('Lien « mot de passe oublié » envoyé à un client'),
  'support-delete': mark("Suppression d'un compte demandée"),
  'support-ask-assistance': mark("Accès d'assistance demandé à un client"),
  'assistance-entered': mark("Entrée dans Kiwibi avec l'accès d'assistance d'un client"),
};

const roleCodes: Record<string, string> = { SuperAdministrator: roleNames.superAdministrator, Administrator: roleNames.administrator };

/** Le détail d'une ligne, lisible : les rôles y sont écrits en code. À lire pendant l'affichage, pour suivre la langue. */
export const actionDetail = (detail: string | null): string | null =>
  detail?.replace(/SuperAdministrator|Administrator/g, (code) => t(roleCodes[code])) ?? null;

/** Une mesure ou un événement du vocabulaire commun, avec ses limites. */
export interface CatalogSignal extends Signal {
  min: number | null;
  max: number | null;
}

/** Un ordre du vocabulaire commun, avec sa durée de validité. */
export interface CatalogOrder extends Order {
  lifetimeSeconds: number;
  canResend: boolean;
}

/** Combien de fois un code sert chez les clients, et où. */
export interface CatalogUse {
  source: 'devices' | 'events' | 'rules' | 'scenarios' | 'schedules' | 'favorites';
  uses: number;
}

export interface SignalRow {
  signal: CatalogSignal;
  uses: CatalogUse[];
  /** Son nom en anglais ; null : pas traduit. */
  english: string | null;
}

/** Les noms d'un ordre en anglais, partie par partie ; ce qui manque reste en français. */
export interface OrderNames {
  name: string | null;
  warning: string | null;
  group: string | null;
  parameters: Record<string, { name: string | null; choices: Record<string, string> | null }> | null;
}

export interface OrderRow {
  order: CatalogOrder;
  uses: CatalogUse[];
  english: OrderNames;
}

export interface CatalogCounts {
  measures: number;
  events: number;
  orders: number;
}

const useNames: Record<CatalogUse['source'], (n: number) => string> = {
  devices: (n) => (n === 1 ? t('{{count}} appareil', { count: n }) : t('{{count}} appareils', { count: n })),
  events: (n) => (n === 1 ? t('{{count}} appareil', { count: n }) : t('{{count}} appareils', { count: n })),
  rules: (n) => (n === 1 ? t("{{count}} règle d'alerte", { count: n }) : t("{{count}} règles d'alerte", { count: n })),
  scenarios: (n) => (n === 1 ? t('{{count}} scénario', { count: n }) : t('{{count}} scénarios', { count: n })),
  schedules: (n) => (n === 1 ? t('{{count}} programmation', { count: n }) : t('{{count}} programmations', { count: n })),
  favorites: (n) => (n === 1 ? t('{{count}} favori', { count: n }) : t('{{count}} favoris', { count: n })),
};

/** « 3 règles d'alerte, 12 appareils » ; vide s'il ne sert nulle part. */
export function describeUses(uses: CatalogUse[]): string {
  return uses.map((u) => useNames[u.source]?.(u.uses) ?? (u.uses > 1 ? t('{{count}} usages', { count: u.uses }) : t('{{count}} usage', { count: u.uses }))).join(', ');
}

/** Une annonce de l'équipe, montrée à tous les clients entre son début et sa fin. */
export interface Announcement {
  id: string;
  kind: AnnouncementKind;
  text: string;
  startsAt: string;
  endsAt: string;
  createdAt: string;
  changedAt: string;
}

export type AnnouncementState = 'coming' | 'current' | 'ended';

export interface AnnouncementRow {
  announcement: Announcement;
  state: AnnouncementState;
}

export type QuestionTopic =
  | 'devices' | 'places' | 'measures' | 'events' | 'alerts' | 'automations' | 'photos' | 'people' | 'account' | 'weather' | 'usage' | 'other';

/** Un besoin noté par l'assistant de Kiwibi : une reformulation sans nom, jamais la question elle-même. */
export interface NeedRow {
  topic: QuestionTopic;
  need: string;
  language: string;
  /** L'assistant qui l'a notée. */
  source: 'kiwibi' | 'administration';
  count: number;
  firstAt: string;
  lastAt: string;
  handledAt: string | null;
}


export interface HelpRow {
  id: string;
  accountId: string;
  account: string;
  authorName: string;
  subject: HelpSubject;
  state: HelpState;
  createdAt: string;
  lastAt: string;
  assignedTo: string | null;
  mine: boolean;
  excerpt: string;
}

export interface HelpDetail {
  id: string;
  accountId: string;
  account: string;
  authorName: string;
  subject: HelpSubject;
  state: HelpState;
  createdAt: string;
  closedAt: string | null;
  context: HelpContext;
  browserName: string | null;
  assignedTo: string | null;
  mine: boolean;
  assistanceOpen: boolean;
  messages: HelpMessage[];
  pending: RequestView[];
}
