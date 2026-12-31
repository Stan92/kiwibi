import { delayText } from './alerts';
import { elementKey } from './elements';
import { dateTime } from './format';
import { dateFormat, locale } from './locale';
import {
  Names, ScenarioCondition, ScenarioDraft, ScenarioGate, ScenarioRun, ScenarioRunStep, WaitingRun, chainText, conditionText, isWait, limitText, lineText, lower, measured,
  elementName, lightsOrder, modeText, modesText, whereOf, lightsText, messagePreview, peopleText, sceneText, stepText, targetText, watchedName,
} from './scenarios';
import { t } from './translation';

/** « 18:07 », à l'heure de ce navigateur. */
const hour = dateFormat({ timeStyle: 'short' });
const at = (date: string): string => hour().format(new Date(date));
const list = (names: string[]): string => new Intl.ListFormat(locale()).format(names);
const capital = (text: string): string => text.charAt(0).toUpperCase() + text.slice(1);

/** Une ligne d'un récit : faite, en échec, en attente, ou sans importance. */
export interface TrailItem {
  mark: 'ok' | 'no' | 'wait' | 'idle';
  title: string;
  detail?: string;
}

const people = (ids: string[], names: Names): string => list(ids.map((id) => names.person?.(id, '') ?? t('une personne partie')));

/** « Fenêtre du salon », ou « Température (Serre) ». */
function checkedName(condition: ScenarioCondition, names: Names): string {
  const device = names.device(condition.deviceId)?.name ?? t('appareil supprimé');
  if (condition.kind === 'state') return watchedName(condition, names) ?? device;
  return t('{{device}} ({{place}})', { device: names.words(condition.deviceId).name(condition.signal ?? ''), place: device });
}

/** « Ouverte », « 12 °C ». Null si Kiwibi ne le savait pas. */
function foundText({ condition, value }: ScenarioGate, names: Names): string | null {
  if (!condition || value === null || value === undefined) return null;
  const words = names.words(condition.deviceId);
  if (condition.kind === 'measure') return measured(words, condition.signal ?? '', +value);
  return words.lasting().find((s) => s.code === condition.signal)?.values.find((v) => v.code === value)?.name ?? value;
}

/** Pourquoi il n'est pas parti : « il ne faisait pas nuit ». */
export function heldText(gate: ScenarioGate, names: Names): string {
  switch (gate.kind) {
    case 'pause': return t('les automatismes étaient en pause');
    case 'night': return t('il ne faisait pas nuit');
    case 'hours': return t("ce n'était pas l'heure choisie");
    case 'day': return t("ce n'était pas un jour choisi");
    case 'mode': return t("la maison n'était pas dans un des modes choisis");
    default: {
      const [name, value] = [checkedName(gate.condition!, names), foundText(gate, names)];
      return value ? t('« {{name}} » était à : {{value}}', { name, value }) : t('l’état de « {{name}} » n’était pas connu', { name });
    }
  }
}

/** Une vérification d'un essai : ce qui est demandé, et ce qu'il en est maintenant. */
function gateItem(gate: ScenarioGate, draft: ScenarioDraft, names: Names): TrailItem {
  const mark = gate.met ? 'ok' : 'no';
  const now = t('Il est {{time}}', { time: hour().format(new Date()) });
  switch (gate.kind) {
    case 'pause': return { mark, title: t('Les automatismes sont en pause') };
    case 'night': return { mark, title: t('Il fait nuit'), detail: gate.met ? t('Oui') : t('Non : il fait encore jour') };
    case 'hours': return { mark, title: t('Entre {{from}} et {{to}}', { from: draft.only?.from, to: draft.only?.to }), detail: now };
    case 'mode': return { mark, title: capital(modesText(draft.modes ?? [])), detail: gate.met ? t('Oui') : t('Non : elle est dans un autre mode') };
    case 'day': return { mark, title: t('Un des jours choisis'), detail: gate.met ? t('Oui') : t("Non : pas aujourd'hui") };
    default: {
      const value = foundText(gate, names);
      const asked = limitText(gate.condition!, names) ?? t('condition à revoir');
      return {
        mark, title: gate.condition!.kind === 'measure' ? t('« {{device}} » : {{condition}}', { device: names.device(gate.condition!.deviceId)?.name, condition: lower(asked) }) : asked,
        detail: value ? t('En ce moment : {{value}}.', { value }) : t('Kiwibi ne le sait pas : appareil hors ligne, ou muet depuis une heure'),
      };
    }
  }
}

/** Pourquoi il ne partirait pas maintenant. */
function refusalText(gate: ScenarioGate, names: Names): string {
  switch (gate.kind) {
    case 'pause': return t('Les automatismes de ce lieu sont en pause.');
    case 'night': return t('Il ne fait pas nuit.');
    case 'hours': return t("Ce n'est pas l'heure choisie.");
    case 'day': return t("Aujourd'hui n'est pas un des jours choisis.");
    case 'mode': return t("La maison n'est pas dans un des modes choisis.");
    default: {
      const [name, value] = [checkedName(gate.condition!, names), foundText(gate, names)];
      return value ? t('« {{name}} » est à : {{value}}.', { name, value }) : t('Kiwibi ne connaît pas l’état de « {{name}} » en ce moment.', { name });
    }
  }
}

/** Une étape d'un essai, dans l'ordre du scénario. « people » : qui recevrait le message. */
export interface ScenarioTrialStep {
  offline: boolean;
  /** Pour une pièce ou une ambiance : ce qui changerait maintenant, et ce qui ne répondrait pas. */
  lights?: string[] | null;
  missed?: string[] | null;
  people: string[] | null;
  text: string | null;
}

/** La réponse à « et si cela arrivait maintenant ? ». */
export interface ScenarioTrial {
  leaves: boolean;
  /** L'appareil surveillé est là pour le déclencher. */
  listening: boolean;
  gates: ScenarioGate[];
  steps: ScenarioTrialStep[];
  back: ScenarioTrialStep | null;
}

const telling = (who: string | null): string => (who === t('moi') ? t('Me prévenir') : capital(t('prévenir {{who}}', { who })));
const asking = (who: string | null): string => (who === t('moi') ? t('Me demander') : t('Demander à {{who}}', { who }));

/** L'essai, raconté : la réponse d'abord, puis chaque étape. */
export function trialStory(trial: ScenarioTrial, draft: ScenarioDraft, names: Names): { leaves: boolean; title: string; reason: string; items: TrailItem[] } {
  const steps = draft.steps.map((step, i): TrailItem => {
    const [found, title] = [trial.steps[i], capital(lineText(step, draft, names) ?? t('étape à revoir'))];
    const mark = trial.leaves ? 'ok' : 'idle';
    if (isWait(step)) return { mark: trial.leaves ? 'wait' : 'idle', title };
    if (step.ask) {
      const who = asking(peopleText(step.ask, whereOf(draft), names));
      return found?.people?.length
        ? { mark: trial.leaves ? 'wait' : 'idle', title: who, detail: t('Question pour {{people}} : « {{text}} ». La suite ne partirait que si la réponse est Oui', { people: list(found.people), text: found.text ?? step.ask.text }) }
        : { mark: 'no', title: who, detail: t('Personne ne pourrait la recevoir en ce moment : heures calmes, ou messages non souhaités') };
    }
    if (step.message) {
      const told = telling(peopleText(step.message, whereOf(draft), names));
      return found?.people?.length
        ? { mark, title: told, detail: t('Message pour {{people}} : « {{text}} »', { people: list(found.people), text: found.text ?? messagePreview(step.message.text, draft, names) }) }
        : { mark: 'no', title: told, detail: t('Personne ne le recevrait : chacun choisit ses messages dans « Mon compte »') };
    }
    if (step.mode) return { mark, title };
    if (step.room || step.scene) {
      const [lights, missed] = [found?.lights ?? [], found?.missed ?? []];
      return {
        mark: missed.length ? 'no' : mark, title,
        detail: [
          lights.length ? step.scene ? t('Ce qui changerait : {{names}}', { names: list(lights) }) : t('Lumières qui changeraient : {{names}}', { names: list(lights) }) : missed.length ? '' : t('Rien à changer en ce moment'),
          missed.length ? t('Injoignables en ce moment : {{names}}', { names: list(missed) }) : '',
        ].filter(Boolean).join('. '),
      };
    }
    return found?.offline
      ? { mark: 'no', title, detail: t('Hors ligne en ce moment : la commande ne partirait pas') } : { mark, title, detail: t('En ligne') };
  });
  const broken = steps.filter((step) => step.mark === 'no').length;
  const refused = trial.gates.find((gate) => !gate.met);
  return {
    leaves: trial.leaves,
    title: !trial.leaves ? t('Rien ne partirait') : broken ? t('Il partirait, mais pas en entier') : t('Tout partirait'),
    reason: refused ? refusalText(refused, names)
      : broken > 1 ? t("{{count}} étapes n'aboutiraient pas.", { count: broken }) : broken ? t("Une étape n'aboutirait pas.") : t('Rien ne le retient en ce moment.'),
    items: [
      { mark: 'ok', title: conditionText(draft, names) ?? '', detail: trial.listening ? t("Supposé, pour l'essai") : t("Supposé, pour l'essai : l'appareil surveillé est hors ligne") },
      ...trial.gates.map((gate) => gateItem(gate, draft, names)), ...steps,
    ],
  };
}

/** La ligne d'une ambiance ; celles de ses commandes ont un appareil, vide s'il n'existe plus. */
const isScene = (step: ScenarioRunStep): boolean => !!step.scene && step.deviceId === null;

/** Le nom d'une commande partie : « Lampe, activé ». */
function commandText(step: ScenarioRunStep, names: Names): { device: string; title: string } {
  if (!step.deviceId && step.room) {
    const room = names.room?.(step.room) ?? t('pièce supprimée');
    return { device: room, title: lightsText(step.data ?? {}, room) };
  }
  if (isScene(step)) {
    const name = names.scene?.(step.scene!) ?? t('ambiance supprimée');
    return { device: name, title: sceneText(name) };
  }
  if (step.mode) {
    const house = names.house?.(step.mode.placeId) ?? t('lieu qui ne se sert plus des modes');
    return { device: house, title: modeText(step.mode.mode, house) };
  }
  const id = step.deviceId ?? '';
  const command = { deviceId: id, type: step.type, data: { ...step.data, ...(step.element && { [elementKey]: step.element }) } };
  const device = targetText(command, names) ?? t('appareil supprimé');
  const what = stepText(command, names) ?? (names.device(id) && names.words(id).order(step.type)?.name);
  return { device, title: what ? `${device}, ${lower(what)}` : device };
}

const reason = (error: string): string => error.replace(/\.$/, '');

/** Le départ s'est arrêté, ou attend, à sa question : elle. */
const pending = (run: ScenarioRun): ScenarioRunStep | null => (run.steps.at(-1)?.ask && (run.result === 'waiting' || run.result === 'stopped') ? run.steps.at(-1)! : null);

/** « Camille a répondu Oui ». */
function answerText({ ask }: ScenarioRunStep, names: Names): string {
  if (typeof ask!.yes !== 'boolean') return t("personne n'a répondu à temps");
  const name = names.person?.(ask!.by ?? '', '') ?? t('une personne partie');
  if (name === t('moi')) return ask!.yes ? t('vous avez répondu Oui') : t('vous avez répondu Non');
  return ask!.yes ? t('{{name}} a répondu Oui', { name }) : t('{{name}} a répondu Non', { name });
}

/** Pourquoi il s'est arrêté à sa question. */
function unaskedText(step: ScenarioRunStep, why: ScenarioGate | null | undefined, names: Names): string {
  if (step.error) return lower(reason(step.error));
  const answer = answerText(step, names);
  return why ? t('{{answer}}, mais {{reason}}', { answer, reason: heldText(why, names) }) : answer;
}

/** « message préparé pour Camille et Léo » : Kiwibi ne sait pas s'il a été lu. Null si le départ n'avait pas que des messages. */
function told(run: ScenarioRun, names: Names): string | null {
  const steps = run.steps.filter((step) => !step.wait && !step.ask);
  if (!steps.length || steps.some((step) => !step.told)) return null;
  return t('message préparé pour {{people}}', { people: people([...new Set(steps.flatMap((step) => step.told!))], names) });
}

/** Ce qu'il en a été d'un départ : « fait », « en attente de la réponse », ou la première raison d'un échec. */
export function runText(run: ScenarioRun, names: Names): string {
  const question = pending(run);
  if (question) return run.result === 'waiting' ? t('une réponse est attendue avant {{time}}', { time: at(run.nextAt!) }) : unaskedText(question, run.why, names);
  switch (run.result) {
    case 'done': return told(run, names) ?? t('fait');
    case 'sent': return t('envoyé, sans réponse pour l’instant');
    case 'waiting': return t('la suite à {{time}}', { time: at(run.nextAt!) });
    case 'stopped': return t("arrêté pendant l'attente");
    case 'held': return heldText(run.why!, names);
    default: {
      const failed = run.steps.find((step) => step.error);
      if (!failed) return t('non abouti');
      return t('non abouti ({{device}} : {{error}})', { device: failed.told ? t('message') : commandText(failed, names).device, error: lower(reason(failed.error!)) });
    }
  }
}

/** Le dernier départ d'un scénario, sur sa ligne : « Parti le … », « Pas parti le … ». */
export function lastText(last: ScenarioRun | null, names: Names): string {
  if (!last) return t('Jamais parti');
  const seen = { date: dateTime(last.lastAt ?? last.at), run: runText(last, names) };
  if (last.result === 'held') return t('Pas parti le {{date}} : {{run}}', seen);
  // Une attente finie met à jour « lastAt » : le départ, lui, a commencé avant.
  const left = { ...seen, date: dateTime(last.at) };
  return last.back ? t('Retour le {{date}} : {{run}}', left) : t('Parti le {{date}} : {{run}}', left);
}

/** Un départ raconté : une phrase, quand, et le détail. */
export interface RunStory {
  mark: 'ok' | 'no' | 'wait' | 'idle';
  title: string;
  when: string;
  items: TrailItem[];
  /** L'appareil qui n'a pas répondu, ou dont l'état manquait. */
  missed: string | null;
}

export function runStory(run: ScenarioRun, names: Names): RunStory {
  const what = runText(run, names);
  const items = [{ mark: 'ok' as const, title: run.back ? t("Ce n'était plus le cas") : t("Le déclencheur est arrivé"), detail: at(run.at) }, ...itemsOf(run, names)];
  if (run.result === 'held') {
    const count = run.count ?? 1;
    return {
      mark: 'idle', title: t('Pas parti : {{reason}}', { reason: what }),
      when: count > 1 ? t('{{date}} · {{count}} fois, jusqu’à {{time}}', { date: dateTime(run.at), count, time: at(run.lastAt ?? run.at) }) : dateTime(run.at),
      items: [items[0], { mark: 'no', title: capital(what), detail: t("Rien n'est parti : c'est ce que demande « Seulement si », ou une pause") }],
      missed: run.why!.condition && !run.why!.value ? run.why!.condition.deviceId : null,
    };
  }
  const titles = {
    done: told(run, names) ? capital(what) : t("Tout s'est bien passé"), sent: t('Envoyé, sans réponse pour l’instant'),
    waiting: pending(run) ? capital(what) : t('En cours : la suite à {{time}}', { time: at(run.nextAt ?? run.at) }), stopped: pending(run) ? capital(what) : t("Arrêté pendant l'attente"), failed: capital(what),
  };
  const failed = run.steps.find((step) => step.error && !step.told);
  return {
    mark: run.result === 'done' ? 'ok' : run.result === 'failed' ? 'no' : run.result === 'waiting' ? 'wait' : 'idle',
    title: run.back ? t('Et après : {{run}}', { run: lower(titles[run.result]) }) : titles[run.result], when: dateTime(run.at), items, missed: failed?.deviceId ?? null,
  };
}

/** Une ligne par étape : les lumières d'une pièce, ou les réglages d'une ambiance, se racontent ensemble. */
function itemsOf(run: ScenarioRun, names: Names): TrailItem[] {
  return run.steps.flatMap((step, i): TrailItem[] => {
    if (!step.room && !step.scene) return [itemOf(step, i === run.steps.length - 1, run, names)];
    if (step.deviceId !== null) return [];
    const next = run.steps.findIndex((one, at) => at > i && !((one.room || one.scene) && one.deviceId !== null));
    return [togetherItem(step, run.steps.slice(i + 1, next < 0 ? undefined : next), run, names)];
  });
}

/** « Éteindre les lumières : Salon », ou « Lancer l'ambiance : Film », puis ce qu'il en a été de chacun. */
function togetherItem(step: ScenarioRunStep, parts: ScenarioRunStep[], run: ScenarioRun, names: Names): TrailItem {
  const { title } = commandText(step, names);
  if (step.error) return { mark: 'no', title, detail: reason(step.error) };
  const on = step.data?.[lightsOrder] === 'on';
  const told = step.scene
    ? { sent: (names: string) => t('Réglés : {{names}}', { names }), already: (names: string) => t('Déjà ainsi : {{names}}', { names }), none: t('Rien à changer à ce moment-là') }
    : {
        sent: (names: string) => (on ? t('Allumées : {{names}}', { names }) : t('Éteintes : {{names}}', { names })),
        already: (names: string) => (on ? t('Déjà allumées : {{names}}', { names }) : t('Déjà éteintes : {{names}}', { names })), none: t('Aucune lumière à ce moment-là'),
      };
  const nameOf = (one: ScenarioRunStep) => {
    const command = { deviceId: one.deviceId, type: one.type, data: { ...one.data, ...(one.element && { [elementKey]: one.element }) } };
    return elementName(command, names) ?? names.device(one.deviceId!)?.name ?? t('appareil supprimé');
  };
  const [lost, sent] = [parts.filter((one) => one.error), list([...new Set(parts.filter((one) => !one.error).map(nameOf))])];
  const already = list(step.already ?? []);
  const waiting = !!sent && run.result === 'sent';
  return {
    mark: lost.length ? 'no' : waiting ? 'wait' : 'ok', title,
    detail: [
      !sent ? '' : waiting ? t('Envoyé, sans réponse pour l’instant : {{names}}', { names: sent }) : told.sent(sent),
      already && told.already(already),
      ...lost.map((one) => t('« {{name}} » : {{error}}', { name: nameOf(one), error: lower(reason(one.error!)) })),
      parts.length || already ? '' : told.none,
    ].filter(Boolean).join('. '),
  };
}

function itemOf(step: ScenarioRunStep, last: boolean, run: ScenarioRun, names: Names): TrailItem {
  if (step.wait) {
    const running = last && run.result === 'waiting';
    return {
      mark: running ? 'wait' : last && run.result === 'stopped' ? 'idle' : 'ok', title: capital(t('attendre {{delay}}', { delay: delayText(step.wait) })),
      detail: [
        step.again ? (step.again > 1 ? t('Repartie de zéro {{count}} fois', { count: step.again }) : t('Repartie de zéro une fois')) : '',
        step.late ? t('Suite faite avec {{delay}} de retard : Kiwibi était arrêté', { delay: delayText(step.late) }) : '',
        running ? t("Jusqu'à {{time}}", { time: at(run.nextAt!) }) : last && run.result === 'stopped' ? t("Arrêté ici : la suite n'est pas partie") : '',
      ].filter(Boolean).join('. '),
    };
  }
  if (step.ask) {
    const [stuck, title] = [pending(run) === step, step.told?.length ? asking(people(step.told, names)) : t("Demander d'abord")];
    if (stuck && run.result === 'waiting') return { mark: 'wait', title, detail: t('Réponse attendue avant {{time}}', { time: at(run.nextAt!) }) };
    return stuck
      ? { mark: step.error || run.why ? 'no' : 'idle', title, detail: `${capital(unaskedText(step, run.why, names))}. ${t("La suite n'est pas partie")}` }
      : { mark: 'ok', title, detail: capital(answerText(step, names)) };
  }
  if (step.told) {
    return step.error ? { mark: 'no', title: t("Prévenir quelqu'un"), detail: reason(step.error) }
      : { mark: 'ok', title: telling(people(step.told, names)), detail: t('Message préparé') };
  }
  const { title } = commandText(step, names);
  if (step.error) return { mark: 'no', title, detail: reason(step.error) };
  return run.result === 'sent' ? { mark: 'wait', title, detail: t('Envoyé, sans réponse pour l’instant') } : { mark: 'ok', title };
}

/** « Dans 3 minutes : Lampe, désactivé ». */
export function waitingText({ next, nextAt, scenarioId, asking }: WaitingRun, scenarios: (ScenarioDraft & { id: string })[], names: Names, now: number): string {
  const draft = scenarios.find((one) => one.id === scenarioId);
  const what = chainText(next, (step) => (draft && lineText(step, draft, names)) ?? t('étape à revoir'));
  if (asking) return t('Attend une réponse avant {{time}}. Si Oui : {{command}}', { time: at(nextAt), command: what });
  const minutes = Math.ceil((Date.parse(nextAt) - now) / 60_000);
  return minutes < 1 ? t('Dans un instant : {{command}}', { command: what }) : t('Dans {{delay}} : {{command}}', { delay: delayText(minutes), command: what });
}
