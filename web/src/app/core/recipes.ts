import { AlertKind, AlertRule, Comparison, RuleDraft } from './alerts';
import { ElementKind, elementKey, everyElement, label, split } from './elements';
import { DeviceReports, Values, Vocabulary } from './catalog';
import { RoomLight, RoomTarget } from './rooms';
import { ScenarioDevice, ScenarioDraft, emptyScenario, emptyStep, lower } from './scenarios';
import { Schedule, Timetable, everyDay } from './schedules';
import { Target, targetsOf } from './targets';
import { mark, t } from './translation';

/** Ce qu'une recette surveille : une mesure, une ouverture, un passage, ou la présence d'un appareil. */
type Watch = 'temperature' | 'humidity' | 'co2' | 'opening' | 'motion' | 'device' | 'life';

/** Un automatisme tout prêt : une à trois questions, puis une règle, un scénario ou une programmation ordinaires. Les textes sont des clés. */
export interface Recipe {
  code: string;
  name: string;
  /** Ce qu'il faut avoir, pour qui ne l'a pas. */
  needs: string;
  icon: string;
  family: 'when' | 'then' | 'if';
  makes: 'rule' | 'scenario' | 'schedule';
  watch?: Watch;
  /** Une lampe à allumer. */
  lamp?: true;
  /** Les lumières d'une pièce, ou de toute la maison, à éteindre. */
  room?: true;
  comparison?: Comparison;
  /** Un point de départ, toujours montré avant d'activer. */
  threshold?: number;
  minutes?: number;
  /** L'autre façon de surveiller la même mesure : la voir changer vite, de tant en tant de minutes. */
  fast?: { size: number; minutes: number };
  /** Le nom de l'appareil dit que c'est le bon. Sans cela, on demande : Kiwibi ne sait pas où est une sonde. */
  hint?: RegExp;
  /** Une surveillance sur laquelle on pourrait trop compter. */
  careful?: boolean;
  /** Pour une lampe allumée par un scénario : l'éteindre après ce nombre de minutes, proposé d'avance. */
  off?: number;
  /** Trop de questions pour une page de recette : elle ouvre la fenêtre des règles, déjà remplie. */
  opens?: AlertKind;
}

export const recipes: Recipe[] = [
  {
    code: 'freezer', name: mark('Le congélateur se réchauffe'), needs: mark('Il faut une sonde de température.'), icon: 'bi-thermometer-high', family: 'when',
    makes: 'rule', watch: 'temperature', comparison: 'above', threshold: -15, minutes: 10, fast: { size: 3, minutes: 60 }, hint: /cong[ée]l|freez/i, careful: true,
  },
  {
    code: 'door-light', name: mark("Allumer quand la porte s'ouvre, la nuit"), needs: mark("Il faut un détecteur d'ouverture et une lampe."), icon: 'bi-door-open', family: 'then',
    makes: 'scenario', watch: 'opening', lamp: true, off: 10,
  },
  {
    code: 'passage-light', name: mark('Lumière au passage'), needs: mark('Il faut un détecteur de mouvement et une lampe.'), icon: 'bi-person-walking', family: 'then',
    makes: 'scenario', watch: 'motion', lamp: true, off: 5,
  },
  { code: 'sunset-light', name: mark('Allumer au coucher du soleil'), needs: mark('Il faut une lampe.'), icon: 'bi-sunset', family: 'if', makes: 'schedule', lamp: true },
  {
    code: 'window', name: mark('Une fenêtre est restée ouverte'), needs: mark("Il faut un détecteur d'ouverture."), icon: 'bi-window', family: 'when',
    makes: 'rule', watch: 'opening', minutes: 15,
  },
  { code: 'silent', name: mark('Un appareil ne répond plus'), needs: mark('Il faut un appareil.'), icon: 'bi-wifi-off', family: 'when', makes: 'rule', watch: 'device', minutes: 30 },
  {
    code: 'frost', name: mark('Risque de gel'), needs: mark('Il faut une sonde de température.'), icon: 'bi-snow', family: 'when',
    makes: 'rule', watch: 'temperature', comparison: 'below', threshold: 3, minutes: 10, careful: true,
  },
  {
    code: 'damp', name: mark('Trop humide'), needs: mark("Il faut une mesure d'humidité."), icon: 'bi-droplet', family: 'when',
    makes: 'rule', watch: 'humidity', comparison: 'above', threshold: 70, minutes: 60,
  },
  {
    code: 'air', name: mark('Air à renouveler'), needs: mark('Il faut une mesure de CO₂.'), icon: 'bi-wind', family: 'when',
    makes: 'rule', watch: 'co2', comparison: 'above', threshold: 1000, minutes: 10,
  },
  {
    code: 'watch-over', name: mark('Veiller sur un proche'), needs: mark("Il faut un détecteur de mouvement ou de porte chez cette personne."), icon: 'bi-person-heart', family: 'when',
    makes: 'rule', watch: 'life', opens: 'silence',
  },
  { code: 'lights-off', name: mark('Tout éteindre le soir'), needs: mark('Il faut une lampe ou une ampoule.'), icon: 'bi-moon', family: 'if', makes: 'schedule', room: true },
];

/** Les appareils du compte, et de quoi nommer ce qu'ils font. */
export interface RecipeWorld {
  devices: ScenarioDevice[];
  words(device: string): Vocabulary;
  place(id: string): string;
  /** Ce que chaque carte a déjà annoncé. Null tant que ce n'est pas lu : aucun passage n'est alors proposé. */
  reports: DeviceReports | null;
  lights: RoomLight[] | null;
}

/** Ce qui peut être surveillé. */
export interface Subject {
  key: string;
  name: string;
  deviceId: string;
  placeId: string;
  signal: string | null;
  element: string | null;
  /** La valeur attendue d'un état : « open », « on ». Null : un événement, une mesure, une absence. */
  state: string | null;
}

/** Une commande prête à partir : allumer une lampe. */
export interface Lamp {
  key: string;
  name: string;
  deviceId: string;
  placeId: string;
  type: string;
  data: Values;
}

const located = (name: string, device: ScenarioDevice, world: RecipeWorld): string =>
  t('{{device}} ({{place}})', { device: name, place: world.place(device.placeId) });

/** L'état d'une ouverture : une carte peut le nommer à sa façon, mais « open » est l'une de ses valeurs. */
function openingOf(kind: ElementKind, words: Vocabulary): string | null {
  const found = words.lasting().find((s) => split(s.code)?.kind === kind.kind && s.values.some((v) => v.code === 'open'));
  return found && (kind.category === 'contact' || split(found.code)!.code === 'contact') ? found.code : null;
}

const passages = ['motion', 'person', 'presence', 'occupancy'];

/** Un mouvement signalé par une carte, ou l'état d'un détecteur qu'elle porte. */
function passagesOf(device: ScenarioDevice, world: RecipeWorld): Subject[] {
  const [words, one] = [world.words(device.id), { deviceId: device.id, placeId: device.placeId }];
  const told = new Set(world.reports?.[device.id]?.signals.map((code) => code.split('.', 1)[0]));
  const events = words.list('event').filter((s) => passages.includes(s.code) && told.has(s.code));
  return [
    ...device.elements.flatMap((element) => {
      const name = located(label(element, words.kind(element.kind)?.name ?? ''), device, world);
      return words.lasting()
        .filter((s) => split(s.code)?.kind === element.kind && passages.includes(split(s.code)!.code) && s.values.some((v) => v.code === 'on'))
        .map((s) => ({ ...one, key: `${device.id} ${element.id} ${s.code}`, name, signal: s.code, element: element.id, state: 'on' }));
    }),
    ...events.map((event) => ({
      ...one, key: `${device.id} ${event.code}`, signal: event.code, element: null, state: null,
      name: located(events.length > 1 ? t('{{name}}, {{event}}', { name: device.name, event: lower(event.name) }) : device.name, device, world),
    })),
  ];
}

export function subjectsOf({ watch }: Pick<Recipe, 'watch'>, world: RecipeWorld): Subject[] {
  // Un signe de vie : quelqu'un passe, ou une porte s'ouvre.
  if (watch === 'life') return (['motion', 'opening'] as const).flatMap((one) => subjectsOf({ watch: one }, world));
  return world.devices.flatMap((device): Subject[] => {
    const words = world.words(device.id);
    const one = { deviceId: device.id, placeId: device.placeId };
    switch (watch) {
      case undefined: return [];
      case 'motion': return passagesOf(device, world);
      case 'device': return [{ ...one, key: device.id, name: located(device.name, device, world), signal: null, element: null, state: null }];
      case 'opening': return device.elements.flatMap((element) => {
        const kind = words.kind(element.kind);
        const signal = kind && openingOf(kind, words);
        return signal ? [{ ...one, key: `${device.id} ${element.id}`, name: located(label(element, kind.name), device, world), signal, element: element.id, state: 'open' }] : [];
      });
      default: {
        // Le CO₂ n'est pas au catalogue commun : une carte le nomme comme elle veut.
        const metrics = [...new Set(device.metrics.map((metric) => metric.split('.')[0]))];
        const signal = metrics.find((code) => code === watch || (watch === 'co2' && /co[2₂]/i.test(words.name(code))));
        return signal ? [{ ...one, key: device.id, name: located(device.name, device, world), signal, element: null, state: null }] : [];
      }
    }
  });
}

/** De quoi allumer cette cible. Null si ce n'est ni une lampe ni une prise. */
function switched(target: Target): { type: string; data: Values } | null {
  const order = target.orders.find((o) => o.code === 'switch' || split(o.code)?.code === 'on');
  const [only, ...others] = order?.parameters ?? [];
  if (!only || others.length || !(only.kind === 'switch' || only.choices.some((c) => c.code === 'on'))) return null;
  return { type: order!.code, data: { [only.code]: 'on', ...(target.element && { element: target.element }) } };
}

export function lampsOf({ lamp }: Recipe, world: RecipeWorld): Lamp[] {
  if (!lamp) return [];
  return world.devices.flatMap((device) => targetsOf(device, world.words(device.id))
    .filter((target) => target.element !== everyElement)
    .flatMap((target) => {
      const command = switched(target);
      return command ? [{
        ...command, key: `${device.id} ${target.kind ?? ''} ${target.element ?? ''}`, name: located(target.name, device, world), deviceId: device.id, placeId: device.placeId,
      }] : [];
    }));
}

export const possible = (recipe: Recipe, world: RecipeWorld): boolean =>
  (!recipe.watch || subjectsOf(recipe, world).length > 0) && (!recipe.lamp || lampsOf(recipe, world).length > 0) && (!recipe.room || !!world.lights?.length);

/** Celles qui ont un rôle pour cet appareil : ce qu'elles surveillent, ou ce qu'elles commandent. */
export const recipesFor = (device: string, world: RecipeWorld): Recipe[] => recipes.filter((recipe) =>
  // Veiller sur quelqu'un regarde tout un lieu, pas un détecteur.
  !recipe.opens && possible(recipe, world) && [...subjectsOf(recipe, world), ...lampsOf(recipe, world), ...(recipe.room ? world.lights ?? [] : [])].some((one) => one.deviceId === device));

/** Le choix évident : celui dont le nom le dit, ou le seul. Sinon null, on demande. */
export function obvious<T extends { key: string; name: string }>(list: T[], hint?: RegExp): string | null {
  const fit = hint ? list.filter((one) => hint.test(one.name)) : list;
  return fit.length === 1 ? fit[0].key : null;
}

/** « fast » : prévenir quand la mesure change vite, plutôt qu'au-delà d'un seuil. */
export const ruleOf = (recipe: Recipe, subject: Subject, threshold: number | null, minutes: number, fast = false): RuleDraft => ({
  name: t(recipe.name), placeId: null, deviceId: subject.deviceId, signal: subject.signal, minutes, element: subject.element,
  kind: recipe.watch === 'device' ? 'offline' : recipe.watch === 'opening' ? 'state' : fast ? 'change' : 'measure',
  state: subject.state,
  comparison: recipe.comparison ?? null, threshold: recipe.comparison ? threshold : null,
});

/** La même lampe, à éteindre : seule la valeur change, pas l'ampoule visée. */
const offOf = ({ deviceId, type, data }: Lamp) =>
  ({ deviceId, type, data: Object.fromEntries(Object.entries(data).map(([code, value]) => [code, code !== elementKey && value === 'on' ? 'off' : value])) });

/** « off » : les minutes après lesquelles l'éteindre, 0 pour la laisser allumée. « night » : seulement quand il fait nuit. */
export const scenarioOf = (recipe: Recipe, subject: Subject, lamp: Lamp, timeZone: string, { off, night }: { off: number; night: boolean }): ScenarioDraft => ({
  ...emptyScenario(), name: t(recipe.name), deviceId: subject.deviceId, kind: subject.state ? 'state' : 'event', signal: subject.signal, state: subject.state,
  element: subject.element, comparison: null, only: night ? { days: everyDay, from: null, to: null, timeZone, night } : null,
  steps: [{ deviceId: lamp.deviceId, type: lamp.type, data: lamp.data }, ...(off ? [{ ...emptyStep(), wait: off }, offOf(lamp)] : [])],
});

const sameData = (a: Values, b: Values): boolean =>
  JSON.stringify(Object.entries(a).sort()) === JSON.stringify(Object.entries(b).sort());

/** Une règle active qui surveille déjà exactement cela, sur cet appareil ou sur tout son lieu. */
export const sameRule = (rules: AlertRule[], draft: RuleDraft, placeId: string): string | null => rules.find((rule) =>
  rule.enabled && rule.kind === draft.kind && rule.signal === draft.signal && (rule.state ?? null) === (draft.state ?? null)
  && rule.comparison === draft.comparison && rule.threshold === draft.threshold && (rule.kind !== 'change' || rule.minutes === draft.minutes)
  && (rule.deviceId === draft.deviceId || rule.placeId === placeId) && (!rule.element || rule.element === draft.element))?.name ?? null;

/** Un scénario actif qui donne déjà cette commande à cette ouverture. */
export const sameScenario = (scenarios: (ScenarioDraft & { name: string })[], draft: ScenarioDraft): string | null => scenarios.find((one) =>
  one.enabled && one.kind === draft.kind && one.deviceId === draft.deviceId && one.signal === draft.signal && one.state === draft.state
  && (!one.element || one.element === draft.element)
  && one.steps.some((step) => !step.message && step.deviceId === draft.steps[0].deviceId && step.type === draft.steps[0].type && sameData(step.data, draft.steps[0].data)))?.name ?? null;

/** Cette commande part déjà à ce moment-là. */
export const sameSchedule = (schedules: Schedule[], order: Pick<Schedule, 'type' | 'data'> & { deviceId?: string; room?: RoomTarget }, when: Timetable): boolean => schedules.some((one) =>
  one.enabled && !one.undoes && !one.date && one.type === order.type && sameData(one.data, order.data)
  && (order.room ? one.room?.placeId === order.room.placeId && (one.room.roomId ?? null) === order.room.roomId : one.deviceId === order.deviceId)
  && (one.sun ?? null) === (when.sun ?? null) && (when.sun ? (one.sunOffset ?? 0) === when.sunOffset : one.time === when.time));
