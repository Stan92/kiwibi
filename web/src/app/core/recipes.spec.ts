import { AlertRule } from './alerts';
import { Order, Vocabulary } from './catalog';
import { DeviceElement, ElementKind } from './elements';
import { RecipeWorld, lampsOf, obvious, possible, recipes, ruleOf, sameRule, sameSchedule, scenarioOf, subjectsOf } from './recipes';
import { ScenarioDevice } from './scenarios';
import { Schedule } from './schedules';

const recipe = (code: string) => recipes.find((one) => one.code === code)!;
const device = (id: string, changes: Partial<ScenarioDevice> = {}): ScenarioDevice => ({
  id, name: id, placeId: 'p', online: true, capabilities: [], state: {}, metrics: [], contractAt: null, elements: [], kind: { category: 'other', icon: 'bi-cpu', color: 'other' }, ...changes,
});
const element = (id: string, kind: string): DeviceElement => ({ id, kind, name: id, reachable: true, state: null, orders: null });
const order = (code: string, kind: 'switch' | 'number'): Order => ({ code, name: code, parameters: [{ code: 'value', name: '', kind, required: true, choices: [] }] }) as unknown as Order;
const light = { kind: 'light', name: 'Ampoule', group: null, orders: [order('on', 'switch'), order('brightness', 'number')] } as ElementKind;
const contact = {
  kind: 'door', name: 'Porte', group: null, orders: [], category: 'contact',
  states: [{ code: 'contact', name: 'Contact', kind: 'choice', unit: null, alert: false, choices: [{ code: 'open', name: 'Ouverte' }, { code: 'closed', name: 'Fermée' }] }],
} as ElementKind;
const world = (...devices: ScenarioDevice[]): RecipeWorld => ({
  devices, words: () => new Vocabulary([], [order('switch', 'switch')], [light, contact]), place: () => 'Maison', reports: null,
  lights: devices.flatMap((d) => d.elements.filter((e) => e.kind === 'light').map((e) => ({ placeId: d.placeId, roomId: null, name: e.id, deviceId: d.id }))),
});
const names = (w: RecipeWorld) => recipes.filter((one) => possible(one, w)).map((one) => one.code);

describe('recettes', () => {
  it('ne sont possibles qu’avec les bons appareils', () => {
    expect(names(world())).toEqual([]);
    expect(names(world(device('Carte')))).toEqual(['silent']);
    expect(names(world(device('Sonde', { metrics: ['temperature.outside'] })))).toEqual(['freezer', 'silent', 'frost']);
    expect(names(world(device('Portes', { elements: [element('Entrée', 'door')] })))).toEqual(['window', 'silent', 'watch-over']);
    expect(names(world(device('Prise', { capabilities: ['switch'] })))).toEqual(['sunset-light', 'silent']);
    // Une prise n'est pas une lumière : rien à éteindre le soir.
    expect(names(world(device('Une', { elements: [element('Salon', 'light')] })))).toContain('lights-off');
    expect(names(world(device('Tout', { elements: [element('Salon', 'light'), element('Entrée', 'light'), element('Porte', 'door')] }))))
      .toEqual(['door-light', 'sunset-light', 'window', 'silent', 'watch-over', 'lights-off']);
  });

  it('allument une lampe, ampoule par ampoule', () => {
    const home = world(device('Hub', { elements: [element('Salon', 'light'), element('Entrée', 'light')] }));
    expect(lampsOf(recipe('sunset-light'), home).map((l) => [l.name, l.type, l.data])).toEqual([
      ['Salon (Maison)', 'light.on', { value: 'on', element: 'Salon' }], ['Entrée (Maison)', 'light.on', { value: 'on', element: 'Entrée' }],
    ]);
  });

  it('ne devinent pas quelle sonde est dans le congélateur', () => {
    const probes = [{ key: 'a', name: 'Salon' }, { key: 'b', name: 'Sonde du congélateur' }];
    const { hint } = recipe('freezer');
    expect(obvious(probes, hint)).toBe('b');
    expect(obvious([probes[0]], hint)).toBeNull();
    expect(obvious([probes[0]])).toBe('a');
    expect(obvious(probes)).toBeNull();
  });

  it('voient ce qui existe déjà', () => {
    const [subject] = subjectsOf(recipe('freezer'), world(device('Sonde', { metrics: ['temperature'] })));
    const draft = ruleOf(recipe('freezer'), subject, -15, 10);
    const rule = (changes: Partial<AlertRule>): AlertRule[] => [{ ...draft, silence: null, id: '1', target: '', enabled: true, name: 'Froid', ...changes }];
    expect(sameRule(rule({}), draft, 'p')).toBe('Froid');
    expect(sameRule(rule({ deviceId: null, placeId: 'p' }), draft, 'p')).toBe('Froid');
    expect(sameRule(rule({ threshold: -10 }), draft, 'p')).toBeNull();
    expect(sameRule(rule({ enabled: false }), draft, 'p')).toBeNull();

    const [lamp] = lampsOf(recipe('sunset-light'), world(device('Prise', { capabilities: ['switch'] })));
    const when = { date: null, days: '1234567', time: '', timeZone: 'Europe/Paris', sun: 'set' as const, sunOffset: 0 };
    const known = { ...when, deviceId: 'Prise', type: 'switch', data: { value: 'on' }, enabled: true, undoes: null } as unknown as Schedule;
    expect(sameSchedule([known], lamp, when)).toBe(true);
    expect(sameSchedule([{ ...known, sunOffset: 15 }], lamp, when)).toBe(false);

    const night = { ...when, sun: null, time: '23:00' };
    const living = { type: 'lights', data: { lights: 'off' }, room: { placeId: 'p', roomId: 'salon' } };
    const planned = { ...night, ...living, deviceId: null, enabled: true, undoes: null } as unknown as Schedule;
    expect(sameSchedule([planned], living, night)).toBe(true);
    expect(sameSchedule([planned], { ...living, room: { placeId: 'p', roomId: null } }, night)).toBe(false);
  });

  it('n’allument que la nuit', () => {
    const home = world(device('Hub', { elements: [element('Salon', 'light'), element('Porte', 'door')] }));
    const draft = scenarioOf(recipe('door-light'), subjectsOf(recipe('door-light'), home)[0], lampsOf(recipe('door-light'), home)[0], 'Europe/Paris', { off: 10, night: true });
    expect(draft).toMatchObject({
      kind: 'state', signal: 'door.contact', state: 'open', element: 'Porte', only: { night: true, days: '1234567' },
      steps: [{ deviceId: 'Hub', type: 'light.on', data: { value: 'on', element: 'Salon' } }, { wait: 10 }, { deviceId: 'Hub', type: 'light.on', data: { value: 'off', element: 'Salon' } }],
    });
  });

  it('allument au passage, si une carte a déjà signalé un mouvement', () => {
    const [passage, eye] = [recipe('passage-light'), device('Caméra')];
    const words = new Vocabulary([{ code: 'motion', kind: 'event', name: 'Mouvement', unit: null, decimals: 0, alert: false }], [order('switch', 'switch')], []);
    const home: RecipeWorld = { devices: [eye, device('Prise', { capabilities: ['switch'] })], words: () => words, place: () => 'Maison', lights: null, reports: { Caméra: { placeId: 'p', signals: ['motion.garden'] } } };
    expect(possible(passage, { ...home, reports: null })).toBe(false);
    const [subject] = subjectsOf(passage, home);
    expect(subject).toMatchObject({ name: 'Caméra (Maison)', signal: 'motion', state: null });
    expect(scenarioOf(passage, subject, lampsOf(passage, home)[0], 'Europe/Paris', { off: 0, night: false })).toMatchObject({
      kind: 'event', signal: 'motion', state: null, only: null, steps: [{ deviceId: 'Prise', type: 'switch', data: { value: 'on' } }],
    });
  });
});
