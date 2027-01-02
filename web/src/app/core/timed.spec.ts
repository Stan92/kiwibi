import { describe, expect, it } from 'vitest';
import { Order } from './catalog';
import { canTime, durationText, timedStart, untilText } from './timed';

const order = (kind: string, code = 'value'): Order =>
  ({ code: 'test', name: 'Test', parameters: [{ code, name: 'Valeur', kind, required: true, min: 0, max: 100, choices: [] }] }) as unknown as Order;

describe('durées', () => {
  it('se disent en minutes, puis en heures', () => {
    expect([5, 60, 90, 480].map(durationText)).toEqual(['5 min', '1 h', '1 h 30', '8 h']);
  });

  it('ne valent que pour un réglage dont la carte dit la valeur', () => {
    expect(['switch', 'number', 'choice', 'color'].every((kind) => canTime(order(kind)))).toBe(true);
    expect(['text', 'drawing', 'time'].some((kind) => canTime(order(kind)))).toBe(false);
  });

  it("ne valent pas pour une commande réservée à la main", () => {
    const manual = { ...order('number'), manual: true } as Order;
    expect(canTime(manual)).toBe(false);
  });

  it("partent de l'inverse d'une bascule, sinon de la valeur en vigueur", () => {
    expect(timedStart(order('switch', 'state'), { state: 'off' })).toEqual({ state: 'on' });
    expect(timedStart(order('number'), { value: '40' })).toEqual({ value: '40' });
    const lamp = { ...order('choice', 'state') } as Order;
    lamp.parameters[0].choices = [{ code: 'on', name: 'Allumer' }, { code: 'off', name: 'Éteindre' }];
    expect(timedStart(lamp, { state: 'off' })).toEqual({ state: 'on' });
    expect(timedStart(order('number'), null)).toBeNull();
    expect(timedStart(order('number'), {})).toBeNull();
  });

  it("ne disent le jour de la fin que s'il n'est pas aujourd'hui", () => {
    const now = new Date(2026, 11, 21, 17, 0);
    expect(untilText(new Date(2026, 11, 21, 18, 40).toISOString(), now)).toBe("jusqu'à 18:40");
    expect(untilText(new Date(2026, 11, 22, 7, 30).toISOString(), now)).toBe("jusqu'à mardi 07:30");
  });
});
