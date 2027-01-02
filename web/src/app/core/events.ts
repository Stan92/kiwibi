import { Values, Vocabulary, colorOf, summary } from './catalog';
import { DeviceElement, ElementKind, targetOf } from './elements';
import { restartReasons } from './fleet';
import { DeviceCommand, DeviceEvent } from './models';
import { dateFormat } from './locale';
import { mark, t } from './translation';

/** Les objets derrière une carte : pour nommer l'ampoule qu'un ordre visait. */
export interface Targets {
  elements: DeviceElement[];
  kinds: ElementKind[];
}
const noTargets: Targets = { elements: [], kinds: [] };

/** « Salon · Luminosité » pour un ordre qui vise un élément ; le nom de l'ordre seul sinon. */
function aimed(name: string, data: Values, targets: Targets): string {
  const target = targetOf(data, targets.elements, targets.kinds);
  return target ? `${target} · ${name}` : name;
}

/** Les ordres courants ont une icône ; les autres, une icône commune. */
/** L'icône d'un ordre connu ; les autres ont celle des réglages. */
export const orderIcons: Record<string, string> = {
  notify: 'bi-chat-square-text', drawing: 'bi-pencil', switch: 'bi-lightbulb', reboot: 'bi-arrow-clockwise', shutdown: 'bi-power',
  volume: 'bi-volume-up', brightness: 'bi-brightness-high', alarm: 'bi-alarm', ask: 'bi-question-circle', take_photo: 'bi-camera',
  radio: 'bi-music-note-beamed', radio_station: 'bi-music-note-beamed', radio_stations: 'bi-music-note-list', radio_volume: 'bi-volume-up',
};

/** Un ordre donné : son nom, et ce qui a été demandé. */
export function describeOrder(
  command: DeviceCommand, words: Vocabulary, targets = noTargets,
): { name: string; detail: string; color: string | null } {
  const order = words.order(command.type);
  return {
    name: aimed(order?.name ?? command.type, command.data, targets),
    detail: order ? summary(order, command.data, true) : '',
    color: order ? colorOf(order, command.data) : null,
  };
}

/** L'événement que l'IA d'une carte annonce quand elle croit voir quelqu'un. */
export const personSignal = 'person';

/** Vrai si quelqu'un a dit que l'IA de la carte s'était trompée. */
export function refuted(data: Record<string, string>): boolean {
  return 'refuted' in data;
}

/**
 * Ce que l'on sait d'un événement signalé : le score de l'IA de la carte, de 0 à 99, celui du serveur s'il a donné
 * son avis sur la photo, et ce qu'une personne en a dit depuis.
 */
export function reportOf(data: Record<string, string>): string {
  const { score, server_score: server } = data;
  const scores = server ? [score ? t('carte {{score}}', { score }) : '', t('serveur {{score}}', { score: server })] : [score ? t('score {{score}}', { score }) : ''];
  return [...scores, refuted(data) ? t('pas une personne') : ''].filter(Boolean).join(' · ');
}

/** Le détail d'un événement de carte : la raison d'un démarrage (SDK 0.9.0), ou les scores d'une photo. */
function detailOf(event: DeviceEvent): string {
  const reason = event.data['reason'];
  if (event.signal === 'restarted' && reason) return t(restartReasons[reason] ?? restartReasons['unknown']);
  return reportOf(event.data);
}

/** Ce qui a été demandé : « Radio : Activé ». Sans réglage connu, le nom de l'ordre seul. Une couleur est à part. */
function asked(event: DeviceEvent, words: Vocabulary, targets: Targets): { text: string; color: string | null } {
  const { command: code = '', error: _, ...values } = event.data;
  const order = words.order(code);
  const chosen = order && Object.keys(values).length ? summary(order, values, true) : '';
  const name = aimed(order?.name ?? code, event.data, targets);
  return { text: chosen ? t('{{name}} : {{value}}', { name, value: chosen }) : name, color: order ? colorOf(order, values) : null };
}

/** Les erreurs de connexion qu'une carte annonce en revenant (SDK 0.10.0), comme les nomme le serveur. */
const cardErrors: Record<string, string> = {
  wifi_not_found: mark('Réseau Wi-Fi introuvable'),
  wifi_password: mark('Mot de passe Wi-Fi refusé'),
  no_ip: mark("Pas d'adresse sur le réseau"),
  dns: mark('Serveur introuvable'),
  tls: mark('Liaison chiffrée refusée'),
  mqtt_refused: mark('Clé refusée'),
  mqtt_unreachable: mark('Serveur injoignable'),
};

/** « Avant de revenir : Mot de passe Wi-Fi refusé (37 fois) », si la carte a dit pourquoi elle ne pouvait pas se connecter. */
function backFrom(data: Record<string, string>): string {
  const name = cardErrors[data['last_error'] ?? ''];
  if (!name) return '';
  const count = Number(data['count'] ?? '1');
  return count > 1
    ? t('Avant de revenir : {{error}} ({{count}} fois)', { error: t(name), count })
    : t('Avant de revenir : {{error}}', { error: t(name) });
}

/** « Julie · 3 min » : qui a regardé le direct, et combien de temps une fois que c'est fini. */
function watchedBy({ who: name = '', wall, seconds }: Record<string, string>): string {
  // Sur une tablette au mur, on ne sait pas qui a touché l'écran.
  const who = wall ? t('écran mural « {{name}} »', { name }) : name;
  if (!seconds) return who;
  const minutes = Math.round(Number(seconds) / 60);
  return `${who} · ${minutes ? t('{{count}} min', { count: minutes }) : t("moins d'une minute")}`;
}

/**
 * Un événement en clair. « alert » : quelque chose n'a pas marché, ou mérite l'attention. « status » : ce qu'est
 * devenu un ordre ; les autres événements n'en ont pas.
 */
export function describe(
  event: DeviceEvent, words: Vocabulary, targets = noTargets,
): { text: string; detail: string; icon: string; alert: boolean; status: string; color?: string | null } {
  const code = event.data['command'] ?? '';
  const { text: name, color } = asked(event, words, targets);
  switch (event.type) {
    case 'online':
      return { text: t('En ligne'), detail: backFrom(event.data), icon: 'bi-wifi', alert: false, status: '' };
    case 'offline':
      return { text: t('Hors ligne'), detail: '', icon: 'bi-wifi-off', alert: true, status: '' };
    case 'commandDone':
      return { text: name, color, detail: '', icon: orderIcons[code] ?? 'bi-sliders', alert: false, status: t(statusNames.done) };
    case 'commandFailed':
      return { text: name, color, detail: event.data['error'] ?? '', icon: 'bi-x-circle', alert: true, status: t(statusNames.failed) };
    case 'commandExpired':
      return { text: name, color, detail: '', icon: 'bi-hourglass-bottom', alert: true, status: t(statusNames.expired) };
    case 'cardReplaced':
      return { text: t('Carte remplacée'), detail: '', icon: 'bi-arrow-repeat', alert: false, status: '' };
    case 'watchPaused':
      return { text: t('Surveillance en pause'), detail: '', icon: 'bi-pause-circle', alert: false, status: '' };
    case 'watchResumed':
      return { text: t('Surveillance reprise'), detail: '', icon: 'bi-eye', alert: false, status: '' };
    case 'liveWatched':
      return { text: t('Direct regardé'), detail: watchedBy(event.data), icon: 'bi-camera-video', alert: false, status: '' };
    case 'reported': {
      // Une détection démentie n'est plus une alerte.
      const alert = !refuted(event.data) && (words.signal(event.signal ?? '')?.alert ?? false);
      const target = targetOf(event.data, targets.elements, targets.kinds);
      const signal = words.name(event.signal ?? '');
      const text = target ? t('{{name}} : {{value}}', { name: signal, value: target }) : signal;
      return { text, detail: detailOf(event), icon: alert ? 'bi-exclamation-triangle' : 'bi-broadcast', alert, status: '' };
    }
  }
}

/** Des clés : à traduire là où elles s'affichent. */
export const statusNames: Record<DeviceCommand['status'], string> = {
  pending: mark('En attente'),
  sent: mark('Envoyé'),
  done: mark('Fait'),
  failed: mark('Refusé'),
  expired: mark('Sans réponse'),
};

const time = dateFormat({ hour: '2-digit', minute: '2-digit' });

/** Où en est un ordre qui vient d'être donné. */
export function progress(command: DeviceCommand): string {
  switch (command.status) {
    case 'pending':
      return t('En attente du retour de l\'appareil, jusqu\'à {{time}}.', { time: time().format(new Date(command.expiresAt)) });
    case 'sent':
      return t('Envoyé. L\'appareil n\'a pas encore répondu.');
    case 'done':
      return t('C\'est fait, l\'appareil l\'a confirmé.');
    case 'failed':
      return command.error ? t('L\'appareil a refusé : {{error}}.', { error: command.error }) : t('L\'appareil a refusé.');
    case 'expired':
      return t('L\'appareil n\'a pas répondu à temps. L\'ordre est abandonné.');
  }
}
