import { HttpClient, HttpDownloadProgressEvent, HttpEventType, httpResource } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Params } from '@angular/router';
import { firstValueFrom, lastValueFrom, tap } from 'rxjs';
import { RuleChanges, RuleDraft } from './alerts';
import { saveFile } from './download';
import { DeviceElement } from './elements';
import { errorMessage, fileError } from './errors';
import { DeviceCommand } from './models';
import { RoomTarget } from './rooms';
import { SceneResult } from './scenes';
import { ScenarioDraft } from './scenarios';
import { Timetable } from './schedules';
import { mark, t } from './translation';

/** Ce que Kiwibi a lu pour répondre : de quoi ouvrir la page et vérifier. */
export interface Source {
  kind: 'device' | 'measure' | 'events' | 'alerts' | 'places' | 'account' | 'people' | 'signIns' | 'weather' | 'automations' | 'photos' | 'fleet' | 'integrations' | 'history' | 'walls' | 'scenes' | 'guide' | 'faults';
  label: string;
  deviceId: string | null;
  metric: string | null;
  hours: number | null;
  /** Pour le guide : le nom de sa page dans le wiki. */
  page?: string | null;
}

/** Ce que l'assistant propose, règle d'alerte ou commande : rien n'est fait tant que la personne ne l'a pas accepté. */
export interface Proposal {
  id: string;
  state: 'pending' | 'accepted' | 'dismissed';
  rule: RuleDraft | null;
  command: {
    /** Vide pour les lumières d'une pièce, et pour une ambiance. */
    deviceId: string;
    type: string;
    title: string;
    data: Record<string, string>;
    /** Les valeurs en vigueur, si la carte les annonce. */
    current: Record<string, string>;
    online: boolean;
    /** Trop ancienne pour partir. */
    expired: boolean;
    sent: DeviceCommand | null;
    /** Pour une commande à programmer, avec ses prochaines fois. */
    when: Timetable | null;
    upcoming: string[];
    /** Partie sans attendre l'accord de la personne, qui l'avait choisi. */
    automatic: boolean;
    /** Pour une durée, après laquelle Kiwibi remet la valeur d'avant. */
    minutes: number | null;
    /** Les lumières d'une pièce, au lieu d'un appareil, et leurs noms d'aujourd'hui. */
    room?: RoomTarget | null;
    lights?: string[] | null;
    /** Une ambiance, au lieu d'un appareil. À lancer tout de suite : ce qui changerait, et ce qui ne répondrait pas. */
    scene?: string | null;
    changes?: string[] | null;
    missed?: string[] | null;
    /** Ce que le lancement vient de donner : seulement dans la réponse à l'accord. */
    run?: SceneResult | null;
  } | null;
  /** Le nom du lieu ou de l'appareil. Null s'il n'existe plus. */
  target: string | null;
  /** Ceux que la règle surveillerait. « now » : c'est déjà le cas, avec la valeur en cause. */
  devices: { id: string; name: string; now: boolean; value: number | null }[];
  /** Une règle active qui surveille déjà la même chose. */
  same: string | null;
  /** Un changement d'une règle qui existe. */
  change: {
    gesture: 'edit' | 'suspend' | 'resume' | 'delete';
    before: RuleDraft;
    after: RuleDraft;
    enabled: boolean;
    /** Ses alertes en cours, puis toutes, passées comprises. */
    open: number;
    alerts: number;
    /** La règle n'est plus celle que la fiche décrit. */
    outdated: boolean;
  } | null;
  /** Un scénario à créer, et le nom de ses appareils qui existent encore. */
  scenario: { settings: ScenarioDraft; names: Record<string, string>; elements?: Record<string, DeviceElement[]>; people?: Record<string, string> } | null;
  /** Un message pour le créateur de Kiwibi, avec le nom et l'adresse que Kiwibi y joindra. */
  message?: { subject: string; text: string; name: string; email: string } | null;
}
export type RuleProposal = Proposal & { rule: RuleDraft };
export type RuleChangeProposal = Proposal & { change: NonNullable<Proposal['change']> };
export type ScenarioProposal = Proposal & { scenario: NonNullable<Proposal['scenario']> };
export type MessageProposal = Proposal & { message: NonNullable<Proposal['message']> };
export type CommandProposal = Proposal & { command: NonNullable<Proposal['command']> };

/** Ce que Kiwa a remis sous une réponse : un fichier Excel à télécharger, ou un e-mail envoyé à la personne. */
export interface Output {
  id: string;
  kind: 'excel' | 'mail';
  /** Le nom du fichier, ou l'objet de l'e-mail. */
  name: string;
  rows: number;
  sentTo: string | null;
  sent: boolean;
  /** L'e-mail portait le fichier. */
  attached: boolean;
  /** Le fichier se télécharge encore : il est effacé après un jour. */
  available: boolean;
}

/** Une question et sa réponse, en cours ou finie. */
export interface Turn {
  question: string;
  text: string;
  /** L'outil en cours de lecture, tant que la réponse n'a pas commencé. */
  reading: string | null;
  /** Le service qui a répondu. */
  provider: string | null;
  sources: Source[];
  proposals: Proposal[];
  outputs: Output[];
  error: string | null;
  done: boolean;
}

/** Un message gardé ; « provider » est vide pour une question. */
export interface Message {
  text: string;
  provider: string | null;
  sources: Source[];
  proposals: Proposal[];
  /** Absent des réponses gardées avant les fichiers de Kiwa. */
  outputs?: Output[];
}

type Line =
  | { type: 'reading'; tool: string }
  | { type: 'text'; text: string }
  | { type: 'done'; conversation: string; title: string; provider: string; sources: Source[]; proposals: Proposal[]; outputs?: Output[] }
  | { type: 'error'; message: string };

export const maxQuestion = 1000;

const readings: Record<string, string> = {
  list_devices: mark('Lecture des appareils…'),
  get_device: mark('Lecture de l\'état d\'un appareil…'),
  summarize_measure: mark('Lecture des mesures…'),
  time_beyond: mark('Lecture des mesures…'),
  list_events: mark('Lecture des événements…'),
  list_problems: mark('Lecture des alertes…'),
  propose_alert_rule: mark('Préparation de la règle…'),
  list_rules: mark('Lecture des règles…'),
  propose_rule_change: mark('Préparation du changement…'),
  list_commands: mark('Lecture des commandes d\'un appareil…'),
  propose_command: mark('Préparation de la commande…'),
  propose_schedule: mark('Préparation de la programmation…'),
  propose_scene: mark('Préparation de l\'ambiance…'),
  list_scenes: mark('Lecture des ambiances…'),
  propose_scenario: mark('Préparation du scénario…'),
  list_places: mark('Lecture des lieux…'),
  count_devices: mark('Comptage des appareils…'),
  latest_by_place: mark('Comparaison des lieux…'),
  get_account: mark('Lecture du compte…'),
  list_users: mark('Lecture des utilisateurs…'),
  list_sign_ins: mark('Lecture des connexions…'),
  get_weather: mark('Lecture de la météo…'),
  list_alerts: mark('Lecture des alertes…'),
  list_scenarios: mark('Lecture des scénarios…'),
  list_scenario_runs: mark('Lecture des départs d\'un scénario…'),
  list_schedules: mark('Lecture des commandes programmées…'),
  list_photos: mark('Lecture des photos…'),
  list_sessions: mark('Lecture des navigateurs connectés…'),
  get_ai_usage: mark('Lecture de la consommation de l\'IA…'),
  list_faults: mark('Lecture du journal des pannes…'),
  count_faults: mark('Comptage des pannes…'),
  count_events: mark('Comptage des événements…'),
  count_alerts: mark('Comptage des alertes…'),
  count_sign_ins: mark('Comptage des connexions…'),
  count_commands: mark('Comptage des commandes…'),
  read_guide: mark('Lecture du guide…'),
  propose_message: mark('Préparation du message…'),
  note_unanswered: mark('Note de la question…'),
  export_excel: mark('Préparation du fichier Excel…'),
  export_measures: mark('Préparation du fichier Excel…'),
  send_me_email: mark('Envoi de l\'e-mail…'),
};
export const readingName = (tool: string | null) => t((tool && readings[tool]) || mark('Réflexion…'));

export const providerNames: Record<string, string> = { anthropic: 'Claude', openai: 'OpenAI' };

const start = (question: string): Turn => ({ question, text: '', reading: null, provider: null, sources: [], proposals: [], outputs: [], error: null, done: false });

/** La réponse telle qu'elle est arrivée jusqu'ici : un objet par ligne, la dernière est peut-être encore coupée. */
export function turnOf(question: string, received: string): Turn & { conversation: string | null } {
  const turn = { ...start(question), conversation: null as string | null };
  for (const text of received.split('\n').slice(0, -1)) {
    const line = JSON.parse(text) as Line;
    if (line.type === 'text') [turn.text, turn.reading] = [turn.text + line.text, null];
    // Ce qui précède une lecture n'était pas la réponse.
    else if (line.type === 'reading') [turn.text, turn.reading] = ['', line.tool];
    else if (line.type === 'error') [turn.error, turn.done] = [line.message, true];
    else {
      [turn.conversation, turn.provider, turn.sources] = [line.conversation, line.provider, line.sources];
      [turn.proposals, turn.outputs, turn.done] = [line.proposals, line.outputs ?? [], true];
    }
  }
  return turn;
}

/** Les messages gardés, rangés par question. */
export function turnsOf(messages: Message[]): Turn[] {
  const turns: Turn[] = [];
  for (const { text, provider, sources, proposals, outputs } of messages) {
    if (provider === null) turns.push({ ...start(text), done: true });
    else if (turns.length) Object.assign(turns[turns.length - 1], { text, provider, sources, proposals, outputs: outputs ?? [] });
  }
  return turns;
}

/** Les sources qui ne visent pas un appareil : leur page. La météo n'en a pas, elle renvoie à son fournisseur. */
const pages: Partial<Record<Source['kind'], string>> = {
  alerts: '/alerts', places: '/places', account: '/account', people: '/users', signIns: '/sign-ins', automations: '/automations', fleet: '/fleet', integrations: '/integrations', history: '/history', walls: '/walls', faults: '/problems', scenes: '/dashboard',
};

export const weatherSite = 'https://open-meteo.com/';
/** Une page du guide, dans le wiki du projet. */
export const guidePage = (page: string): string => `https://github.com/Stan92/kiwibi/wiki/${encodeURIComponent(page)}`;

/** La page qui montre ce qui a été lu. */
export function linkOf(source: Source): { path: string[]; query: Params } {
  const page = pages[source.kind];
  if (page) return { path: [page], query: {} };
  if (!source.deviceId) return { path: ['/dashboard'], query: {} };
  const path = ['/devices', source.deviceId];
  if (source.kind === 'measure') return { path, query: { tab: 'measures', metric: source.metric, hours: source.hours } };
  if (source.kind === 'photos') return { path, query: { tab: 'photos' } };
  return { path, query: source.kind === 'events' ? { tab: 'journal' } : {} };
}

/** L'appareil dont la page est ouverte, d'après l'adresse. */
export const deviceIn = (url: string): string | null => {
  const found = /^\/devices\/([^/?#]+)/.exec(url);
  return found && decodeURIComponent(found[1]);
};

/** La conversation avec l'assistant. Elle dure autant que la session : changer de page ne l'interrompt pas. */
/** L'assistant pour la personne connectée. */
export interface AiStatus {
  /** Le compte a une clé d'IA valable. */
  available: boolean;
  informal: boolean;
  /** Elle laisse partir sans son accord les commandes qu'il prépare. */
  autoSend: boolean;
  /** Le super administrateur le permet dans ce compte. */
  autoSendAllowed: boolean;
  /** Le serveur de l'IA du compte, s'il en a une. */
  ownHost?: string | null;
}

@Injectable()
export class Assistant {
  private readonly http = inject(HttpClient);
  private readonly rules = inject(RuleChanges);

  /** Ouvert si le compte a une clé d'IA valable. */
  readonly status = httpResource<AiStatus>(() => '/api/ai');
  readonly available = computed(() => this.status.hasValue() && this.status.value().available);
  /** Un compte qui a sa propre IA ne laisse pas non plus partir la voix de ses utilisateurs. */
  readonly mayDictate = computed(() => this.status.hasValue() && !this.status.value().ownHost);

  readonly turns = signal<Turn[]>([]);
  readonly busy = computed(() => this.turns().at(-1)?.done === false);
  readonly conversation = signal<string | null>(null);

  /** Une demande écrite dans une page : le volet s'ouvre et la pose, une fois l'accord donné. */
  readonly wanted = signal<string | null>(null);

  /** Dans une conversation neuve : la précédente parlait d'autre chose, et reste dans la liste. */
  want(question: string): void {
    if (this.busy()) return;
    this.restart();
    this.wanted.set(question);
  }

  async ask(question: string, device: string | null): Promise<void> {
    if (this.busy()) return;
    this.turns.update((turns) => [...turns, start(question)]);
    // La dernière seulement : une fiche plus haut peut être acceptée pendant ce temps.
    const show = (turn: Turn) => this.turns.update((turns) => [...turns.slice(0, -1), turn]);
    let received = '';
    try {
      const body = {
        question, device, conversation: this.conversation(), timeZone: Intl.DateTimeFormat().resolvedOptions().timeZone,
      };
      await lastValueFrom(
        this.http.post('/api/ai/questions', body, { observe: 'events', reportProgress: true, responseType: 'text' }).pipe(
          tap((event) => {
            if (event.type === HttpEventType.DownloadProgress) received = (event as HttpDownloadProgressEvent).partialText ?? '';
            else if (event.type === HttpEventType.Response) received = event.body ?? '';
            else return;
            show(turnOf(question, received));
          }),
        ),
      );
      const turn = turnOf(question, received);
      if (!turn.done) throw new Error();
      if (turn.conversation) this.conversation.set(turn.conversation);
    } catch (error) {
      // Coupée en route, la réponse va au bout sur le serveur : elle se retrouve dans les conversations.
      const message = received
        ? t('La liaison a été coupée. La réponse se trouvera peut-être dans vos conversations.') : errorMessage(await fileError(error));
      show({ ...turnOf(question, received), error: message, done: true });
    }
    // Une clé refusée pendant la réponse ferme peut-être l'assistant.
    if (this.turns().at(-1)?.error) this.status.reload();
  }

  /** Envoie la commande d'une fiche, change sa règle, ou la crée telle que proposée ou telle que modifiée. */
  async accept(proposal: string, rule: RuleDraft | null = null): Promise<Proposal> {
    const accepted = await firstValueFrom(this.http.post<Proposal>(`/api/ai/proposals/${proposal}/accept`, { rule }));
    this.change(proposal, accepted);
    if (accepted.rule || accepted.change) this.rules.count.update((n) => n + 1);
    return accepted;
  }

  /** Envoie au créateur de Kiwibi le message d'une fiche. */
  async send(proposal: string): Promise<void> {
    this.change(proposal, await firstValueFrom(this.http.post<Proposal>(`/api/ai/proposals/${proposal}/send`, null)));
  }

  /** Relit une fiche : l'appareil est revenu en ligne, ou sa carte a répondu. */
  async refresh(proposal: string): Promise<void> {
    this.change(proposal, await firstValueFrom(this.http.get<Proposal>(`/api/ai/proposals/${proposal}`)));
  }

  /** Le fichier préparé par Kiwa, enregistré par le navigateur. */
  async download(output: Output): Promise<void> {
    saveFile(await firstValueFrom(this.http.get(`/api/ai/files/${output.id}`, { responseType: 'blob' })), output.name);
  }

  async dismiss(proposal: string): Promise<void> {
    await firstValueFrom(this.http.post(`/api/ai/proposals/${proposal}/dismiss`, null));
    this.change(proposal, { state: 'dismissed' });
  }

  private change(id: string, changes: Partial<Proposal>): void {
    this.turns.update((turns) =>
      turns.map((turn) => ({ ...turn, proposals: turn.proposals.map((p) => (p.id === id ? { ...p, ...changes } : p)) })),
    );
  }

  restart(): void {
    if (this.busy()) return;
    this.conversation.set(null);
    this.turns.set([]);
  }

  async open(conversation: string): Promise<void> {
    if (this.busy()) return;
    const messages = await firstValueFrom(this.http.get<Message[]>(`/api/ai/conversations/${conversation}`));
    this.conversation.set(conversation);
    this.turns.set(turnsOf(messages));
  }

  async remove(conversation: string): Promise<void> {
    await firstValueFrom(this.http.delete(`/api/ai/conversations/${conversation}`));
    if (this.conversation() === conversation) this.restart();
  }
}
