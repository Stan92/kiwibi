import { Order, OrderParameter, Vocabulary } from './catalog';
import { DeviceElement, ElementKind } from './elements';
import { Names, conditionText, emptyScenario, missing, orderIcon, sentence, stepText, targetText } from './scenarios';
import { runText } from './scenario-runs';
import { orderOf, targetFor, targetsOf, valuesFor } from './targets';

const value = (kind: OrderParameter['kind'], more: Partial<OrderParameter> = {}): OrderParameter =>
  ({ code: 'value', name: 'Valeur', kind, required: true, min: null, max: null, choices: [], unit: null, ...more });
const order = (code: string, name: string, parameters: OrderParameter[] = []): Order => ({ code, name, parameters, warning: null, group: null });
const kind: ElementKind = {
  kind: 'light', name: 'Ampoule', group: 'Ampoules',
  orders: [order('on', 'Allumée', [value('switch')]), order('brightness', 'Luminosité', [value('number', { unit: '%' })]),
    order('name', 'Nom', [value('text')]), order('remove', 'Retirer')],
};
const full = kind.orders.map((o) => ({ ...o, code: `light.${o.code}` }));
const words = new Vocabulary([], [order('light_pairing', 'Ajouter une ampoule'), order('shutdown', 'Éteindre'), ...full], [kind]);
const lamp = (id: string, name: string, orders: string[] | null = null): DeviceElement =>
  ({ id, kind: 'light', name, reachable: true, state: { on: 'off', brightness: '80' }, orders });
const home = { name: 'Home', capabilities: ['light_pairing', 'shutdown'], state: {}, elements: [lamp('a4c1', 'Salon'), lamp('00abcd12', '', ['on'])] };
const names: Names = { words: () => words, device: (id) => (id === 'home' ? home : undefined) };
const step = (type: string, data: Record<string, string>) => ({ deviceId: 'home', type, data });

describe('ce qui se commande', () => {
  it('propose chaque ampoule avant sa passerelle, avec ce qu’elle comprend', () => {
    expect(targetsOf(home, words).map((one) => [one.name, one.orders.map((o) => o.name)])).toEqual([
      ['Toutes les ampoules', ['Allumer ou éteindre', 'Luminosité']], ['Salon', ['Allumer ou éteindre', 'Luminosité']], ['Ampoule cd12', ['Allumer ou éteindre']], ['Home', ['Ajouter une ampoule']],
    ]);
    // Une sorte que la carte ne décrit plus, un appareil sans rien à recevoir.
    expect(targetsOf({ ...home, capabilities: [], elements: [{ ...lamp('x', 'Porte'), kind: 'door' }] }, words)).toEqual([]);
  });

  it('part des réglages en vigueur de l’ampoule', () => {
    const [all, salon] = targetsOf(home, words);
    expect(valuesFor(all, orderOf(all, 'light.on', {})!, home)).toMatchObject({ element: '*' });
    expect(targetFor(targetsOf(home, words), 'light.on', { element: '*' })?.name).toBe('Toutes les ampoules');
    expect(targetFor(targetsOf(home, words), 'light.on', { element: 'partie' })).toBeUndefined();
    expect(valuesFor(salon, orderOf(salon, 'light.on', {})!, home)).toEqual({ value: 'off', element: 'a4c1' });
    expect(valuesFor(salon, orderOf(salon, 'light.brightness', {})!, home)).toEqual({ value: '80', element: 'a4c1' });
    expect(orderOf(salon, 'light.remove', {})).toBeNull();
  });

  it('se lit avec le nom de l’ampoule', () => {
    const off = step('light.on', { element: 'a4c1', value: 'off' });
    expect([targetText(off, names), stepText(off, names)]).toEqual(['Salon (Home)', 'Éteindre']);
    expect(stepText(step('light.brightness', { element: 'a4c1', value: '40' }), names)).toBe('Luminosité : 40 %');
    expect(orderIcon(words.order('light.on'))).toBe('bi-power');
    expect(targetText(step('light.on', { element: '*', value: 'off' }), names)).toBe('Toutes les ampoules (Home)');
    // Retirée de la passerelle, ou pas choisie : la commande est à revoir.
    expect(stepText(step('light.on', { element: 'partie', value: 'off' }), names)).toBeNull();
    expect(stepText(step('light.on', { value: 'off' }), names)).toBeNull();
    expect(targetText({ ...off, deviceId: 'autre' }, names)).toBeNull();
    const run = { at: '', back: false, result: 'failed' as const, steps: [{ deviceId: 'home', type: 'light.on', commandId: 'c', error: 'Injoignable.', element: '00abcd12' }] };
    expect(runText(run, names)).toBe('non abouti (Ampoule cd12 (Home) : injoignable)');
  });

  it('déclenche sur un état, et agit quand il cesse', () => {
    const all = step('light.on', { element: '*', value: 'off' });
    const draft = {
      ...emptyScenario(), name: 'Nuit', deviceId: 'home', kind: 'state' as const, signal: 'light.on', state: 'on', element: 'a4c1', minutes: 30,
      steps: [all], after: { threshold: null, step: all },
    };
    expect(missing(draft, names)).toEqual([]);
    expect(sentence(draft, names)).toBe(
      "quand « Home » : Salon : Allumée (oui) depuis 30 minutes, alors Toutes les ampoules (Home), éteindre. Puis, quand ce n'est plus le cas : Toutes les ampoules (Home), éteindre.");
    expect(conditionText({ ...draft, element: null }, names)).toBe('Allumée : oui');
    // L'ampoule n'est plus là, ou l'état n'a pas cette valeur.
    expect(conditionText({ ...draft, element: 'partie' }, names)).toBeNull();
    expect(conditionText({ ...draft, state: 'bleu' }, names)).toBeNull();
  });
});
