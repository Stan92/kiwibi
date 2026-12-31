import { Order, OrderParameter, Vocabulary, groupOrders, settingOf, summary } from './catalog';

const parameter = (code: string, kind: OrderParameter['kind'], more: Partial<OrderParameter> = {}): OrderParameter => ({
  code, name: code, kind, required: true, min: null, max: null, choices: [], unit: null, ...more,
});
const volume: Order = { code: 'volume', name: 'Volume', warning: null, parameters: [parameter('value', 'number', { unit: '%' })] };
const alarm: Order = {
  code: 'alarm', name: 'Réveil', warning: null,
  parameters: [parameter('enabled', 'switch'), parameter('time', 'time'), parameter('days', 'days')],
};

describe('catalogue', () => {
  const words = new Vocabulary([
    { code: 'temperature', kind: 'measure', name: 'Température', unit: '°C', decimals: 1, alert: false },
    { code: 'humidity', kind: 'measure', name: 'Humidité', unit: '%', decimals: 0, alert: false },
  ]);

  it('écrit les mesures à la française, avec leur unité', () => {
    expect(words.measure({ metric: 'temperature', value: 21.44 })).toBe('21,4 °C');
    expect(words.measure({ metric: 'humidity', value: 48.4 })).toBe('48 %');
    expect(words.measure({ metric: 'co2', value: 415 })).toBe('415');
    expect(words.name('temperature.outside')).toBe('Température (outside)');
    expect(words.name('co2')).toBe('co2');
  });

  it('écrit une plage, ou une seule valeur si rien ne change à l’affichage', () => {
    expect(words.range('humidity', 45, 52)).toBe('de 45 à 52 %');
    expect(words.range('temperature', 20.01, 20.02)).toBe('20 °C');
  });

  it('lit les réglages dans l’état annoncé par la carte', () => {
    const state = { volume: '40', alarm_enabled: 'on', alarm_time: '07:30', alarm_days: '21' };
    expect(settingOf(volume, state)).toEqual({ value: '40' });
    expect(summary(volume, { value: '40' })).toBe('40 %');
    expect(summary(alarm, settingOf(alarm, state)!)).toBe('Activé · 07:30 · lun, mar');
    expect(settingOf(alarm, {})).toBeNull();
  });
});

describe('fonctions d’un appareil', () => {
  it('a une carte par fonction, et finit par l’appareil lui-même', () => {
    const order = (code: string, group: string | null = null): Order => ({ code, name: code, warning: null, group, parameters: [] });
    const groups = groupOrders([order('reboot'), order('radio', 'Radio'), order('alarm', 'Réveils'), order('radio_skip', 'Radio'), order('night')]);
    expect(groups.map((g) => [g.name, ...g.orders.map((o) => o.code)])).toEqual([
      ['Radio', 'radio', 'radio_skip'], ['Réveils', 'alarm'], ['Appareil', 'reboot', 'night'],
    ]);
  });
});
