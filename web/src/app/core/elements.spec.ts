import { describe, expect, it } from 'vitest';
import { Category, Order } from './catalog';
import { DeviceElement, ElementKind, bulbOf, countText, fullIntensity, iconOf, isLight, kelvinColor, label, lightOf, modeOf, readColor, split, stateWords, targetOf } from './elements';

const on: Order = { code: 'on', name: 'Allumée', parameters: [], warning: null };
const kind: ElementKind = { kind: 'light', name: 'Ampoule', group: 'Ampoules', orders: [on] };
const lamp = (id: string, name: string, state: Record<string, string> | null = null): DeviceElement =>
  ({ id, kind: 'light', name, reachable: true, state, orders: null });

describe('éléments', () => {
  it('nomme un élément sans nom par sa sorte et la fin de son identifiant', () => {
    expect(label(lamp('0017880104abcd12', ''), 'Ampoule')).toBe('Ampoule cd12');
    expect(label(lamp('a4c1', 'Salon'), 'Ampoule')).toBe('Salon');
  });

  it("retrouve l'élément visé par un ordre", () => {
    const elements = [lamp('a4c1', 'Salon')];
    expect(targetOf({ element: 'a4c1' }, elements, [kind])).toBe('Salon');
    expect(targetOf({ element: 'ffff00001234' }, elements, [kind])).toBe('Ampoule 1234');
    expect(targetOf({ value: 'on' }, elements, [kind])).toBeNull();
  });

  it('sépare la sorte et le code', () => {
    expect(split('light.on')).toEqual({ kind: 'light', code: 'on' });
    expect(split('reboot')).toBeNull();
  });

  describe('états décrits par la carte', () => {
    const doors: ElementKind = {
      kind: 'door', name: 'Porte', group: 'Portes', orders: [], category: 'contact',
      states: [
        { code: 'contact', name: 'Contact', kind: 'choice', unit: null, alert: false, choices: [{ code: 'open', name: 'Ouverte' }] },
        { code: 'battery', name: 'Pile', kind: 'number', unit: '%', alert: false, choices: [] },
        { code: 'battery_low', name: 'Pile à remplacer', kind: 'switch', unit: null, alert: true, choices: [] },
        { code: 'locked', name: 'Verrouillée', kind: 'switch', unit: null, alert: false, choices: [] },
      ],
    };

    it('les écrit sans rien savoir du capteur', () => {
      expect(stateWords(doors, { contact: 'open', battery: '85', battery_low: 'off', locked: 'on' }))
        .toEqual({ words: ['Ouverte', 'Pile 85 %', 'Verrouillée : oui'], alerts: [] });
      // Un problème à part ; un choix ou un code inconnu ne casse rien.
      expect(stateWords(doors, { contact: 'ajar', battery_low: 'on', later: 'x' })).toEqual({ words: ['ajar'], alerts: ['Pile à remplacer'] });
      expect(stateWords(doors, null)).toEqual({ words: [], alerts: [] });
      expect(stateWords(kind, { on: 'on' })).toEqual({ words: [], alerts: [] });
    });

    it('les montre dans un favori, sans interrupteur', () => {
      const door = { ...lamp('a4c1', 'Entrée', { contact: 'open', battery: '85' }), kind: 'door' };
      expect(bulbOf(doors, door)).toMatchObject({ name: 'Entrée', text: 'Ouverte · Pile 85 %', on: null, light: null, alerts: [] });
      expect(bulbOf(doors, { ...door, state: null }).text).toBe('État pas encore connu');
      expect(bulbOf(kind, lamp('a', 'Salon', { on: 'on' })).text).toBe('Allumée');
    });

    it('prend l’icône de la catégorie, et celle d’une ampoule pour ce qui s’allume', () => {
      const categories: Category[] = [{ code: 'contact', name: 'Ouverture', icon: 'bi-door-open', color: 'humidity' }];
      expect(iconOf(doors, categories)).toBe('bi-door-open');
      expect(iconOf({ ...doors, category: null }, categories)).toBe('bi-cpu');
      expect(iconOf(kind, categories, true)).toBe('bi-lightbulb-fill');
      expect(iconOf({ ...kind, category: 'contact' }, categories, true)).toBe('bi-door-open');
    });
  });

  it('compte les ampoules allumées', () => {
    const elements = [lamp('a', 'A', { on: 'on' }), lamp('b', 'B', { on: 'off' }), lamp('c', 'C')];
    expect(countText(kind, elements)).toBe('1 allumée sur 3');
    expect(countText(kind, [lamp('a', 'A', { on: 'on' }), lamp('b', 'B', { on: 'on' })])).toBe('2 allumées sur 2');
    expect(countText(kind, [])).toBe('');
  });

  it('dit si le blanc ou la couleur est en vigueur', () => {
    expect(modeOf({ white: '2700' })).toBe('white');
    expect(modeOf({ color: 'ff8800' })).toBe('color');
    expect(modeOf({ on: 'on' })).toBeNull();
    expect(modeOf(null)).toBeNull();
  });

  it('lit une couleur du navigateur', () => {
    expect(readColor('#FF8800')).toBe('ff8800');
    expect(readColor('rouge')).toBeNull();
  });

  it('ramène une couleur à pleine intensité', () => {
    expect(fullIntensity('800000')).toBe('ff0000');
    expect(fullIntensity('402010')).toBe('ff8040');
    expect(fullIntensity('000000')).toBe('ffffff');
  });

  it('donne la couleur d’un blanc chaud ou froid', () => {
    const warm = kelvinColor(2700);
    expect(warm.slice(0, 2)).toBe('ff');
    expect(parseInt(warm.slice(4), 16)).toBeLessThan(120);
    // 6 500 K : presque blanc.
    expect(kelvinColor(6500)).toMatch(/^(f[0-9a-f]){3}$/);
  });

  it('montre la couleur que donne une ampoule allumée, et rien si elle est éteinte', () => {
    expect(lightOf({ on: 'on', color: 'ff8800' })).toBe('ff8800');
    expect(lightOf({ on: 'off', color: 'ff8800' })).toBeNull();
    expect(lightOf({ on: 'on', white: '2700' })).toBe(kelvinColor(2700));
    expect(lightOf(null)).toBeNull();
  });

  it('choisit une icône lisible sur la couleur', () => {
    expect(isLight('ffd60a')).toBe(true);
    expect(isLight('0a3d91')).toBe(false);
  });
});
