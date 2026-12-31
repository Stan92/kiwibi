import { AlertKind, Condition, delayText, stateText } from './alerts';
import { Order, Values, Vocabulary, summary, weekDays } from './catalog';
import { DeviceElement, allName, elementKey, everyElement, label, split } from './elements';
import { DeviceKind, Person } from './models';
import { locale } from './locale';
import { HouseMode, ModeTarget, modeName, modeNames, modeOf } from './modes';
import { RoomTarget } from './rooms';
import { Schedule, everyDay, timetableText } from './schedules';
import { sunHour } from './sun';
import { asAction } from './targets';
import { mark, t } from './translation';

/** Une étape d'un scénario : une commande, vide tant que rien n'est choisi, un message ou une attente (le reste ne compte alors pas). */
export interface ScenarioStep {
  deviceId: string;
  type: string;
  data: Values;
  message?: ScenarioMessage | null;
  /** Attendre, en minutes, avant de faire la suite. */
  wait?: number | null;
  /** Les lumières d'une pièce, à la place d'un appareil. */
  room?: RoomTarget | null;
  /** Une ambiance à lancer, telle qu'elle sera à ce moment-là. */
  scene?: string | null;
  /** Changer le mode de la maison d'un lieu. */
  mode?: ModeTarget | null;
  /** Une question : ce qui la suit ne part que si la réponse est Oui. */
  ask?: ScenarioQuestion | null;
}

export interface ScenarioQuestion extends ScenarioMessage {
  /** Le temps laissé pour répondre. */
  minutes: number;
}

export interface ScenarioMessage {
  /** Null : toutes celles qui ont accès au lieu du déclencheur. */
  people: string[] | null;
  /** Peut contenir des marques, voir « messageMarks ». */
  text: string;
}

/** Une personne qu'un scénario peut prévenir, et les lieux auxquels elle a accès. */
export interface ScenarioPerson {
  id: string;
  displayName: string;
  placeIds: string[];
}

/** « Seulement si » : des jours (« 12345 »), et des heures qui peuvent passer minuit. */
export interface ScenarioHours {
  days: string;
  from: string | null;
  to: string | null;
  timeZone: string;
  /** Seulement quand il fait nuit, au lieu d'heures. */
  night?: boolean;
}

/** « Seulement si » un autre appareil le permet : une mesure d'un côté d'un seuil, ou l'état d'une chose précise. */
export interface ScenarioCondition extends Condition {
  deviceId: string;
  kind: 'measure' | 'state';
  element: string | null;
}

/** Ce qui se surveille ou se vérifie sur un appareil. */
type Watched = Pick<ScenarioDraft, 'deviceId' | 'placeId' | 'kind' | 'signal' | 'state' | 'element' | 'comparison' | 'threshold'>;

/** Ce qui se règle dans un scénario. */
export interface ScenarioDraft extends Condition {
  name: string;
  /** Vide si c'est le mode de la maison qui le déclenche. */
  deviceId: string;
  /** Alors, son lieu ; « state » est le mode où elle passe. */
  placeId?: string | null;
  /** « Seulement si » la maison est dans l'un de ces modes ; vide : dans n'importe lequel. */
  modes?: HouseMode[] | null;
  minutes: number;
  only: ScenarioHours | null;
  /** Toutes doivent être vraies pour qu'il parte. */
  conditions?: ScenarioCondition[] | null;
  steps: ScenarioStep[];
  /** Pour un état : le seul élément surveillé. Null : n'importe lequel de sa sorte. */
  element?: string | null;
  /** Une commande quand la mesure est revenue de l'autre côté de ce second seuil, ou quand l'état a cessé (sans seuil). */
  after: { threshold: number | null; step: ScenarioStep | null } | null;
  enabled: boolean;
}

/** Une vérification faite avant de partir, et sa réponse. */
export interface ScenarioGate {
  kind: 'pause' | 'night' | 'hours' | 'day' | 'device' | 'mode';
  met: boolean;
  /** Pour un appareil : ce qui lui est demandé, et la valeur trouvée. Null : Kiwibi ne la connaît pas. */
  condition?: ScenarioCondition | null;
  value?: string | null;
}

export interface ScenarioRunStep {
  deviceId: string | null;
  type: string;
  commandId: string | null;
  error: string | null;
  /** Une pièce : d'abord sa ligne, sans appareil, avec les lumières qui étaient déjà comme il faut ; puis une ligne par lumière. */
  room?: RoomTarget | null;
  already?: string[] | null;
  /** Une ambiance : de même, d'abord sa ligne, puis une par commande. */
  scene?: string | null;
  element?: string | null;
  /** Les réglages courts de la commande ; absents des anciens départs. */
  data?: Values | null;
  /** Pour un message : les personnes pour qui il a été préparé. */
  told?: string[] | null;
  mode?: ModeTarget | null;
  /** Pour une question (« told » : à qui) : la réponse, et de qui. Sans réponse, « yes » est null. */
  ask?: { minutes: number; yes?: boolean | null; by?: string | null } | null;
  /** Pour une attente : ses minutes, combien de fois elle est repartie de zéro, et le retard de la suite. */
  wait?: number | null;
  again?: number;
  late?: number | null;
}

export interface ScenarioRun {
  at: string;
  /** Le retour : « Et après ». */
  back: boolean;
  /** « held » : il aurait pu partir, mais quelque chose l'a retenu. */
  result: 'sent' | 'done' | 'failed' | 'waiting' | 'stopped' | 'held';
  steps: ScenarioRunStep[];
  why?: ScenarioGate | null;
  /** Retenu plusieurs fois dans l'heure pour la même raison : combien, et la dernière. */
  count?: number;
  lastAt?: string | null;
  /** La fin de l'attente en cours. */
  nextAt?: string | null;
}

/** Un départ qui attend de faire la suite, et ce qu'il fera alors. */
export interface WaitingRun {
  id: string;
  scenarioId: string;
  name: string;
  nextAt: string;
  next: ScenarioStep[];
  /** Il attend une réponse, jusqu'à « nextAt » au plus. */
  asking: boolean;
}

export interface Scenario extends ScenarioDraft {
  id: string;
  engaged: boolean;
  /** Pourquoi Kiwibi l'a suspendu de lui-même. */
  suspended: string | null;
  last: ScenarioRun | null;
  author: Person | null;
}

/** Un appareil à choisir dans un scénario. */
export interface ScenarioDevice {
  id: string;
  name: string;
  placeId: string;
  online: boolean;
  capabilities: string[];
  state: Values;
  metrics: string[];
  contractAt: string | null;
  /** Ce qu'il porte derrière lui et qui se commande aussi : ses ampoules. */
  elements: DeviceElement[];
  /** Son icône et sa teinte. */
  kind: DeviceKind;
  /** Sa pièce, s'il en a une. */
  roomId?: string | null;
}

export interface Automations {
  scenarios: Scenario[];
  schedules: Schedule[];
  devices: ScenarioDevice[];
  people: ScenarioPerson[];
  waiting: WaitingRun[];
}

/** De quoi nommer ce que contient un scénario. */
export interface Names {
  words(device: string): Vocabulary;
  device(id: string): { name: string; elements?: DeviceElement[] } | undefined;
  /** Le nom d'une pièce, ou du lieu entier. */
  room?(target: RoomTarget): string | undefined;
  /** Le nom d'une ambiance. */
  scene?(id: string): string | undefined;
  /** Le nom d'un lieu qui se sert des modes de la maison. */
  house?(place: string): string | undefined;
  /** Le nom d'une personne qui a accès au lieu de cet appareil, ou à ce lieu ; « moi » pour celle qui regarde. */
  person?(id: string, device: string): string | undefined;
}

export const lower = (text: string): string => text.charAt(0).toLowerCase() + text.slice(1);

export const maxSteps = 8;
export const maxConditions = 3;
export const maxWaits = 3;
export const maxWait = 1440;
export const maxMessage = 200;
/** Ce que Kiwibi remplace dans un message au moment du départ. Le serveur comprend les deux écritures. */
export const messageMarks = {
  fr: { device: '{appareil}', time: '{heure}', value: '{valeur}' },
  en: { device: '{device}', time: '{time}', value: '{value}' },
};
const saysValue = (text: string): boolean => /\{(valeur|value)\}/.test(text);

/** L'ordre des lumières d'une pièce, et le nom de sa seule valeur : « on » ou « off ». */
export const lightsOrder = 'lights';
/** « Éteindre les lumières : Salon ». Les noms sont libres : Kiwibi ne devine pas « du » ou « de la ». */
export const lightsText = (data: Values, room: string): string =>
  data[lightsOrder] === 'on' ? t('Allumer les lumières : {{room}}', { room }) : t('Éteindre les lumières : {{room}}', { room });
export const lightsIcon = (data: Values): string => (data[lightsOrder] === 'off' ? 'bi-lightbulb-off' : 'bi-lightbulb');

/** L'ordre d'une ambiance entière : aucune carte ne le reçoit. */
export const sceneOrder = 'scene';
export const sceneIcon = 'bi-stars';
export const sceneText = (name: string): string => t("Lancer l'ambiance : {{name}}", { name });

/** « Passer « Maison » en « Absent » ». */
export const modeText = (mode: HouseMode, house: string): string => t('Passer « {{place}} » en « {{mode}} »', { place: house, mode: modeName(mode) });

export const emptyStep = (): ScenarioStep => ({ deviceId: '', type: '', data: {} });
export const isWait = (step: ScenarioStep): boolean => step.wait !== null && step.wait !== undefined;
/** Une étape qui retient ce qui la suit. */
export const holds = (step: ScenarioStep): boolean => isWait(step) || !!step.ask;
export const askMinutes = [5, 15, 60];
export const askIcon = 'bi-question-circle';
export const emptyCondition = (): ScenarioCondition =>
  ({ deviceId: '', kind: 'measure', signal: null, state: null, element: null, comparison: null, threshold: null });
export const emptyScenario = (): ScenarioDraft => ({
  name: t('Nouveau scénario'), deviceId: '', kind: 'measure', signal: null, state: null, element: null, comparison: 'above', threshold: null, minutes: 0,
  only: null, conditions: [], steps: [], after: null, enabled: true,
});

/** De quoi nommer, d'après ce que le serveur a envoyé. « me » : la personne connectée. */
export function namesOf(all: Automations | null, words: (device: string) => Vocabulary, me: string | null, room?: Names['room'], scene?: Names['scene'], house?: Names['house']): Names {
  const [devices, people] = [new Map(all?.devices.map((d) => [d.id, d])), new Map(all?.people.map((p) => [p.id, p]))];
  return {
    words,
    device: (id) => devices.get(id),
    room,
    scene,
    house,
    person: (id, device) => {
      const [found, place] = [people.get(id), devices.get(device)?.placeId ?? device];
      // Sans appareil, pour le journal : il suffit de la connaître.
      return !found || (place && !found.placeIds.includes(place)) ? undefined : id === me ? t('moi') : found.displayName;
    },
  };
}

/** Ce que le serveur attend, sans ce qu'il ajoute lui-même. */
export const draftOf = ({ name, deviceId, placeId, modes, kind, signal, state, element, comparison, threshold, minutes, only, conditions, steps, after, enabled }: ScenarioDraft): ScenarioDraft =>
  ({ name, deviceId: deviceId ?? '', placeId: placeId ?? null, modes: modes ?? [], kind, signal, state: state ?? null, element: element ?? null, comparison, threshold, minutes, only, conditions: conditions ?? [], steps, after, enabled });

/** `name` est une clé : à traduire là où elle s'affiche. */
export const kindChoices: { kind: AlertKind; name: string; icon: string }[] = [
  { kind: 'measure', name: mark('Une mesure'), icon: 'bi-speedometer2' },
  { kind: 'event', name: mark('Un événement'), icon: 'bi-lightning-charge' },
  { kind: 'state', name: mark('Un état'), icon: 'bi-toggle-on' },
  { kind: 'offline', name: mark('Passe hors ligne'), icon: 'bi-wifi-off' },
  { kind: 'online', name: mark('Revient en ligne'), icon: 'bi-wifi' },
  { kind: 'mode', name: mark('Le mode de la maison'), icon: 'bi-house-heart' },
];
export const kindIcon = (kind: AlertKind): string => kindChoices.find((k) => k.kind === kind)!.icon;

export function orderIcon(order: Order | undefined): string {
  switch (order?.parameters[0]?.kind) {
    case 'switch': return 'bi-power';
    case 'number': return 'bi-sliders';
    case 'text': return 'bi-chat-left-text';
    case 'choice': return 'bi-list-ul';
    default: return 'bi-send';
  }
}

/** L'icône d'une étape et sa couleur. */
export function stepIcon(step: ScenarioStep, names: Names): { family: 'then' | 'tell' | 'if'; icon: string } {
  if (isWait(step)) return { family: 'if', icon: 'bi-hourglass-split' };
  if (step.ask) return { family: 'tell', icon: askIcon };
  if (step.room) return { family: 'then', icon: lightsIcon(step.data) };
  if (step.type === sceneOrder) return { family: 'then', icon: sceneIcon };
  if (step.mode) return { family: 'then', icon: modeOf(step.mode.mode).icon };
  return step.message ? { family: 'tell', icon: 'bi-chat-dots' } : { family: 'then', icon: orderIcon(names.words(step.deviceId).order(step.type)) };
}

/** Espace insécable : le nombre et son unité restent sur la même ligne. */
export const measured = (words: Vocabulary, metric: string, value: number): string => words.measure({ metric, value }).replace(' ', '\u00a0');

/** « Humidité au-dessus de 70 % ». Null s'il manque quelque chose. */
export function conditionText(draft: Watched, names: Names): string | null {
  if (draft.kind === 'mode') {
    const place = names.house?.(draft.placeId ?? '');
    return place && draft.state ? t('« {{place}} » passe en « {{mode}} »', { place, mode: modeName(draft.state as HouseMode) }) : null;
  }
  if (!names.device(draft.deviceId)) return null;
  if (draft.kind === 'offline' || draft.kind === 'online') return t(kindChoices.find((k) => k.kind === draft.kind)!.name);
  if (!draft.signal) return null;
  const words = names.words(draft.deviceId);
  if (draft.kind === 'event') return words.name(draft.signal);
  if (draft.kind === 'state') {
    const known = words.lasting().find((s) => s.code === draft.signal);
    const watched = draft.element ? watchedName(draft, names) : null;
    if (!known?.values.some((v) => v.code === draft.state) || (draft.element && !watched)) return null;
    return stateText({ ...draft, elementName: watched }, words);
  }
  if (draft.threshold === null) return null;
  const [name, limit] = [words.name(draft.signal), measured(words, draft.signal, draft.threshold)];
  return draft.comparison === 'below' ? t('{{name}} au-dessous de {{limit}}', { name, limit }) : t('{{name}} au-dessus de {{limit}}', { name, limit });
}

/** « Fenêtre du salon : Fermée ». Null s'il manque quelque chose, dont la chose précise à vérifier. */
export const limitText = (condition: ScenarioCondition, names: Names): string | null =>
  condition.kind === 'state' && !condition.element ? null : conditionText(condition, names);

/** « Entrée » : la porte surveillée. Null si sa carte ne l'annonce plus. */
export function watchedName({ deviceId, signal, element }: Watched, names: Names): string | null {
  const [found, kind] = [names.device(deviceId)?.elements?.find((e) => e.id === element), split(signal ?? '')?.kind];
  return found && found.kind === kind ? label(found, names.words(deviceId).kind(kind)?.name ?? '') : null;
}

/** « depuis 5 minutes ». Vide si rien n'est demandé. */
export function durationText({ kind, minutes }: Pick<ScenarioDraft, 'kind' | 'minutes'>): string {
  if (!minutes || kind === 'event' || kind === 'mode') return '';
  return kind === 'online' ? t('après plus de {{delay}} d\'absence', { delay: delayText(minutes) }) : t('depuis {{delay}}', { delay: delayText(minutes) });
}

/** « Tous les jours, de 18:00 à 07:00 ». Null s'il manque quelque chose. */
export function hoursText({ days, from, to, night }: ScenarioHours): string | null {
  if (!days || !from !== !to || (from && from === to)) return null;
  const when = days === everyDay ? t('Tous les jours') : [...days].map((d) => t(weekDays[+d - 1])).join(', ');
  if (night) return t('{{days}}, quand il fait nuit', { days: when });
  return from ? t('{{days}}, de {{from}} à {{to}}', { days: when, from, to }) : when;
}

/** « Camille et Léo ». Null si personne n'est choisi, ou si l'une d'elles n'a plus accès au lieu. */
export function peopleText({ people }: ScenarioMessage, where: string, names: Names): string | null {
  if (!people) return t('tout le lieu');
  const known = people.map((id) => names.person?.(id, where));
  return known.length && known.every(Boolean) ? new Intl.ListFormat(locale()).format(known as string[]) : null;
}

/** Ce qui sera reçu, avec des valeurs d'exemple : le seuil, et l'heure qu'il est. */
export function messagePreview(text: string, draft: ScenarioDraft, names: Names): string {
  const value = draft.signal && draft.threshold !== null ? measured(names.words(draft.deviceId), draft.signal, draft.threshold) : '…';
  return text.replace(/\{(appareil|device|heure|time|valeur|value)\}/g, (_, mark: string) =>
    mark === 'appareil' || mark === 'device' ? (names.device(draft.deviceId)?.name ?? names.house?.(draft.placeId ?? '') ?? '') : mark === 'heure' || mark === 'time' ? sunHour().format(new Date()) : value);
}

/** Une étape complète, en mots : « Ventilateur, activé », « prévenir Camille : « Trop chaud » ». Null s'il manque quelque chose. */
export function lineText(step: ScenarioStep | null, draft: ScenarioDraft, names: Names): string | null {
  if (!step) return null;
  if (isWait(step)) {
    return Number.isInteger(step.wait) && step.wait! >= 1 && step.wait! <= maxWait ? t('attendre {{delay}}', { delay: delayText(step.wait!) }) : null;
  }
  if (step.ask) {
    const [who, text] = [peopleText(step.ask, whereOf(draft), names), step.ask.text.trim()];
    if (!who || !text || (draft.kind !== 'measure' && saysValue(text))) return null;
    return who === t('moi') ? t('me demander : « {{text}} »', { text }) : t('demander à {{who}} : « {{text}} »', { who, text });
  }
  if (step.message) {
    const [who, text] = [peopleText(step.message, whereOf(draft), names), step.message.text.trim()];
    if (!who || !text || (draft.kind !== 'measure' && saysValue(text))) return null;
    return who === t('moi') ? t('me prévenir : « {{text}} »', { text }) : t('prévenir {{who}} : « {{text}} »', { who, text });
  }
  const what = stepText(step, names);
  if (step.room || step.scene || step.mode) return what && lower(what);
  return what && `${targetText(step, names)}, ${lower(what)}`;
}

/** D'où part un scénario : son appareil surveillé, ou le lieu dont le mode change. */
export const whereOf = ({ deviceId, placeId }: Pick<ScenarioDraft, 'deviceId' | 'placeId'>): string => deviceId || (placeId ?? '');

/** « Ventilateur : Activé ». Null s'il manque quelque chose, ou si la carte n'a plus cette commande. */
export function stepText(step: Command, names: Names): string | null {
  if (step.room) {
    const room = names.room?.(step.room);
    return room && step.data[lightsOrder] ? lightsText(step.data, room) : null;
  }
  if (step.scene) {
    const name = names.scene?.(step.scene);
    return name ? sceneText(name) : null;
  }
  if (step.mode) {
    const house = names.house?.(step.mode.placeId);
    return house ? modeText(step.mode.mode, house) : null;
  }
  const known = step.deviceId && names.device(step.deviceId) && names.words(step.deviceId).order(step.type);
  if (!known || (split(step.type) && !elementName(step, names))) return null;
  const order = asAction(known);
  if (order.parameters.some((p) => p.required && !step.data[p.code])) return null;
  const detail = summary(order, step.data);
  if (order !== known) return detail;   // « Allumer », sans répéter le nom de la commande
  return detail ? t('{{name}} : {{value}}', { name: order.name, value: detail }) : order.name;
}

type Command = Pick<ScenarioStep, 'type' | 'data' | 'room' | 'scene' | 'mode'> & { deviceId: string | null };

/** « Salon », pour une commande qui vise un élément encore annoncé par sa carte. */
export function elementName({ deviceId, type, data }: Command, names: Names): string | null {
  if (!deviceId) return null;
  const [elements, kind] = [names.device(deviceId)?.elements, split(type)?.kind];
  if (data[elementKey] === everyElement) return elements?.some((e) => e.kind === kind) ? allName(names.words(deviceId).kind(kind ?? '')) : null;
  const element = elements?.find((e) => e.id === data[elementKey]);
  return element ? label(element, names.words(deviceId).kind(split(type)?.kind ?? '')?.name ?? '') : null;
}

/** À qui s'adresse une commande : « Ventilateur », ou « Salon (Passerelle) » pour une ampoule. Null si l'appareil n'existe plus. */
export function targetText(step: Command, names: Names): string | null {
  if (step.room) return names.room?.(step.room) ?? null;
  if (step.scene) return names.scene?.(step.scene) ?? null;
  const device = names.device(step.deviceId ?? '')?.name;
  const element = elementName(step, names);
  return device && element ? `${element} (${device})` : device ?? null;
}

/** « Redescend sous 60 % », ou « Ce n'est plus le cas » pour un état. Null si le second seuil manque, ou s'il est du mauvais côté du premier. */
export function returnText(draft: ScenarioDraft, names: Names): string | null {
  if (draft.kind === 'state') return t("Ce n'est plus le cas");
  const limit = draft.after?.threshold ?? null;
  if (limit === null || draft.threshold === null || !draft.signal) return null;
  const below = draft.comparison === 'below';
  if (below ? limit <= draft.threshold : limit >= draft.threshold) return null;
  const value = measured(names.words(draft.deviceId), draft.signal, limit);
  return below ? t('Remonte au-dessus de {{limit}}', { limit: value }) : t('Redescend sous {{limit}}', { limit: value });
}

/** Ce qu'il reste à remplir. Vide : il peut être enregistré. */
export function missing(draft: ScenarioDraft, names: Names): string[] {
  const list: string[] = [];
  if (!draft.name.trim()) list.push(t('le nom'));
  if (!conditionText(draft, names)) list.push(t('le déclencheur'));
  if (draft.only && !hoursText(draft.only)) list.push(t('les jours ou les heures'));
  if (draft.conditions?.some((c) => !limitText(c, names))) list.push(t('l\'étape « Seulement si »'));
  if (!draft.steps.length || draft.steps.some((step) => !lineText(step, draft, names))) list.push(t('une étape'));
  else if (isWait(draft.steps.at(-1)!)) list.push(t("la suite, après l'attente"));
  else if (draft.steps.at(-1)!.ask) list.push(t('la suite, si la réponse est Oui'));
  if (draft.steps.reduce((sum, step) => sum + (step.wait ?? 0), 0) > maxWait) list.push(t('des attentes plus courtes, 24 heures au plus en tout'));
  if (draft.after && (!returnText(draft, names) || !lineText(draft.after.step, draft, names))) list.push(t('l\'étape « Et après »'));
  return list;
}

/** « La maison est en Présent ou Nuit ». */
export const modesText = (modes: HouseMode[]): string => t('la maison est en {{modes}}', { modes: modeNames(modes) });

/** Le scénario en une phrase, une fois complet. */
export function sentence(draft: ScenarioDraft, names: Names): string {
  const on = (step: ScenarioStep | null) => lineText(step, draft, names) ?? t('étape à revoir');
  const read = conditionText(draft, names) ?? t('condition à revoir');
  // « Entrée : Ouverte » commence par le nom donné à la porte.
  const condition = draft.kind === 'state' && draft.element ? read : lower(read);
  const when = [draft.kind === 'mode' ? t('quand {{condition}}', { condition }) : t('quand « {{device}} » : {{condition}}', { device: names.device(draft.deviceId)?.name, condition }), durationText(draft)].filter(Boolean).join(' ');
  const only = draft.only ? ` (${lower(hoursText(draft.only) ?? t('heures à revoir'))})` : '';
  const limits = (draft.conditions ?? []).map((c) => {
    const text = limitText(c, names) ?? t('condition à revoir');
    // Une mesure ne dit pas d'où elle vient ; un état porte déjà le nom de la chose.
    return c.kind === 'measure' ? t('« {{device}} » : {{condition}}', { device: names.device(c.deviceId)?.name, condition: lower(text) }) : text;
  });
  if (draft.modes?.length) limits.unshift(modesText(draft.modes));
  const provided = limits.length ? t(', seulement si {{conditions}}', { conditions: new Intl.ListFormat(locale()).format(limits) }) : '';
  const back = lower(returnText(draft, names) ?? t('est revenue'));
  const after = draft.after && draft.kind === 'state' ? ' ' + t("Puis, quand ce n'est plus le cas : {{command}}.", { command: on(draft.after.step) })
    : draft.after ? ' ' + t('Puis, quand la mesure {{return}} : {{command}}.', { return: back, command: on(draft.after.step) }) : '';
  return t('{{when}}{{hours}}, alors {{commands}}.{{then}}', { when, hours: only + provided, commands: chainText(draft.steps, on), then: after });
}

/** « Lampe, activé ; puis, 5 minutes plus tard : Lampe, désactivé » */
export function chainText(steps: ScenarioStep[], on: (step: ScenarioStep) => string): string {
  const parts: string[] = [];
  let [delay, asked] = [0, false];
  for (const step of steps) {
    if (isWait(step)) {
      delay += step.wait!;
      continue;
    }
    const later = { delay: delayText(delay), command: on(step) };
    if (asked) parts.push(delay ? t('si Oui, {{delay}} plus tard : {{command}}', later) : t('si Oui : {{command}}', later));
    else parts.push(!delay ? later.command : parts.length ? t('puis, {{delay}} plus tard : {{command}}', later) : t('{{delay}} plus tard : {{command}}', later));
    [delay, asked] = [0, !!step.ask];
  }
  return parts.join(t(' ; '));
}

/** Les automatismes en marche qui commandent cette pièce : la supprimer les suspend. */
export function stoppedWithout(roomId: string, { scenarios, schedules }: Pick<Automations, 'scenarios' | 'schedules'>, room: Names['room']): string[] {
  return using((one) => one.room?.roomId === roomId, scenarios, schedules, (one) => lightsText(one.data, room!(one.room!) ?? ''));
}

/** Les automatismes en marche qui lancent cette ambiance : sans elle, ils s'arrêteront. */
export const launching = ({ id, name }: { id: string; name: string }, { scenarios, schedules }: Pick<Automations, 'scenarios' | 'schedules'>): string[] =>
  using((one) => one.scene === id, scenarios, schedules, () => sceneText(name));

const using = (uses: (one: Pick<ScenarioStep, 'room' | 'scene'>) => boolean, scenarios: Scenario[], schedules: Schedule[], nameOf: (one: Schedule) => string): string[] => [
  ...scenarios.filter((one) => one.enabled && [...one.steps, one.after?.step].some((step) => step && uses(step))).map((one) => t('« {{name}} »', { name: one.name })),
  ...schedules.filter((one) => one.enabled && uses(one)).map((one) => `${nameOf(one)} (${lower(timetableText(one))})`),
];

/** Ce que fait un appareil dans un scénario : il le déclenche, le retient, ou en est commandé. Null : il n'y est pas. */
export function roleIn(one: Scenario, device: string): 'when' | 'if' | 'then' | null {
  if (one.deviceId === device) return 'when';
  if (one.conditions?.some((c) => c.deviceId === device)) return 'if';
  return commandIn(one, device) ? 'then' : null;
}

const commandIn = (one: Scenario, device: string) => [...one.steps, one.after?.step].find((s) => s && !s.message && !s.ask && s.deviceId === device);
