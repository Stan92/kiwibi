import { Order, OrderParameter, Vocabulary } from './catalog';
import { SceneStep, SceneThing, grouped, lookOfSteps, stateOfLine, withLight } from './scenes';

const parameter = (kind: OrderParameter['kind'], unit: string | null = null): OrderParameter =>
  ({ code: 'value', name: '', kind, choices: [], min: null, max: null, unit, required: true });
const order = (code: string, name: string, p: OrderParameter): Order => ({ code, name, group: null, warning: null, parameters: [p] });
const words = new Vocabulary([], [order('volume', 'Volume', parameter('number', '%'))], [{
  kind: 'light', name: 'Ampoule', group: 'Ampoules', orders: [
    order('on', 'Allumée', parameter('switch')), order('brightness', 'Luminosité', parameter('number', '%')),
    order('white', 'Blanc', parameter('number', 'K')), order('color', 'Couleur', parameter('color')),
  ],
}]);
const lamp = (code: string, value: string): SceneStep => ({ deviceId: 'home', type: `light.${code}`, data: { value, element: 'a1' } });
const thing = { deviceId: 'home', element: 'a1', steps: [lamp('on', 'on')] } as SceneThing;

describe('ambiances', () => {
  it("dit d'un trait les réglages d'une ampoule, et réunit ceux qui vont ensemble", () => {
    expect(lookOfSteps([lamp('on', 'on'), lamp('brightness', '20'), lamp('white', '2703')], words)).toMatchObject({ text: 'Allumée · 20 % · blanc chaud', color: null });
    expect(lookOfSteps([lamp('on', 'on'), lamp('color', 'ff8800')], words)).toMatchObject({ text: 'Allumée', color: 'ff8800', light: 'ff8800' });
    expect(lookOfSteps([lamp('on', 'off')], words)).toMatchObject({ text: 'Éteinte', color: null, light: null });
    const volume = { deviceId: 'montre', type: 'volume', data: { value: '40' } };
    expect(lookOfSteps([volume], words).text).toBe('40 %');
    expect(lookOfSteps([{ deviceId: 'prise', type: 'switch', data: { state: 'off' } }], words).text).toBe("À l'arrêt");
    expect(lookOfSteps([volume, { deviceId: 'montre', type: 'switch', data: { state: 'on' } }], words).text).toBe('En marche · 40 %');
    expect(Object.keys(grouped([lamp('on', 'on'), volume, lamp('brightness', '20')]))).toEqual(['home/a1', 'montre/volume']);
  });

  it('le blanc et la couleur s\'excluent, et éteinte, le reste ne compte plus', () => {
    const lit = [lamp('on', 'on'), lamp('brightness', '20'), lamp('white', '2703')];
    expect(withLight(lit, thing, 'color', 'ff8800', 'value')).toEqual([lamp('on', 'on'), lamp('brightness', '20'), lamp('color', 'ff8800')]);
    expect(withLight(lit, thing, 'on', 'off', 'value')).toEqual([lamp('on', 'off')]);
    expect(withLight([lamp('brightness', '20')], thing, 'on', 'on', 'value')[0]).toEqual(lamp('on', 'on'));
  });

  it("une ligne n'est faite que si toutes ses commandes le sont", () => {
    const line = { name: 'Salon', steps: [], commands: ['a', 'b'], error: null };
    expect(stateOfLine(line, { a: 'done' })).toBe('waiting');
    expect(stateOfLine(line, { a: 'done', b: 'done' })).toBe('done');
    expect(stateOfLine(line, { a: 'done', b: 'failed' })).toBe('failed');
    expect(stateOfLine({ ...line, commands: [] }, {})).toBe('same');
    expect(stateOfLine({ ...line, commands: [], error: 'Hors ligne' }, {})).toBe('failed');
  });
});
