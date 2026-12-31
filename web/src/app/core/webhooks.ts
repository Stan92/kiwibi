import { mark } from './translation';

export type WebhookKind =
  | 'alert.opened' | 'alert.closed' | 'device.event' | 'device.online' | 'device.offline' | 'command.done' | 'measure.updated';
export type WebhookState = 'active' | 'paused';
export type WebhookPause = 'manual' | 'failing' | 'gone';
export type WebhookResult = 'delivered' | 'retrying' | 'abandoned' | 'paused';

export interface Webhook {
  id: string;
  name: string;
  url: string;
  kinds: WebhookKind[];
  placeIds: string[];
  deviceIds: string[];
  eventCodes: string[];
  signals: string[];
  measureMinutes: number;
  hasToken: boolean;
  state: WebhookState;
  pausedBecause: WebhookPause | null;
  createdAt: string;
  lastSuccessAt: string | null;
  failingSince: string | null;
  waiting: number;
}

/** Ce qu'on envoie pour créer ou modifier. « token » : null garde l'actuel, vide le retire. */
export interface WebhookSettings {
  name: string;
  url: string;
  kinds: WebhookKind[];
  placeIds: string[];
  deviceIds: string[];
  eventCodes: string[];
  signals: string[];
  measureMinutes: number;
  token: string | null;
}

export interface WebhookSecret {
  id: string;
  secret: string;
}

export interface WebhookAttempt {
  id: string;
  at: string;
  kind: string;
  number: number;
  status: number | null;
  error: string | null;
  durationMs: number;
  result: WebhookResult;
  body: string;
}

/** Dans l'ordre du formulaire. Des clés : traduites à l'affichage. */
export const webhookKinds: { kind: WebhookKind; name: string }[] = [
  { kind: 'alert.opened', name: mark("Une alerte s'ouvre") },
  { kind: 'alert.closed', name: mark('Une alerte se ferme') },
  { kind: 'device.event', name: mark('Un appareil annonce un événement') },
  { kind: 'device.online', name: mark('Un appareil passe en ligne') },
  { kind: 'device.offline', name: mark('Un appareil passe hors ligne') },
  { kind: 'command.done', name: mark('Une commande se termine') },
  { kind: 'measure.updated', name: mark('Une mesure arrive') },
];

export const pauseNames: Record<WebhookPause, string> = {
  manual: mark('En pause'),
  failing: mark('En pause : aucun envoi réussi depuis 24 heures'),
  gone: mark("En pause : l'adresse n'existe plus"),
};

export const resultNames: Record<WebhookResult, string> = {
  delivered: mark('Reçu'),
  retrying: mark('Échec, nouvel essai prévu'),
  abandoned: mark('Échec, abandonné'),
  paused: mark('Échec, webhook mis en pause'),
};

/** Pourquoi aucune réponse n'est venue. */
export const errorNames: Record<string, string> = {
  timeout: mark('Pas de réponse en 15 secondes'),
  address: mark('Adresse privée refusée'),
  connection: mark('Connexion impossible'),
  secret: mark('Secret illisible : renouvelez-le'),
};
