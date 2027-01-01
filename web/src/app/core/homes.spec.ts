import { describe, expect, it } from 'vitest';
import { Home, ZigbeeThing, addable, guessRoom } from './homes';
import { Room } from './rooms';

const room = (id: string, name: string): Room => ({ id, name, placeId: 'p', icon: 'other', things: 0 });
const rooms = [room('s', 'Salon'), room('e', 'Entrée'), room('c', 'Chambre'), room('ce', "Chambre d'enfant")];

describe('la pièce devinée', () => {
  it.each([
    ['salon/lampe', 's'],
    ['Lampe_Salon', 's'],
    ['porte entree', 'e'],
    ["Veilleuse chambre d'enfant", 'ce'],
    ['Chambre', 'c'],
    ['Salonnette', ''],
    ['0x00158d0001a2b3c4', ''],
  ])('%s', (name, expected) => expect(guessRoom(name, rooms)).toBe(expected));

  it('un nom de pièce n\'est jamais lu comme une formule', () => expect(guessRoom('lampe', [room('x', '(.*')])).toBe(''));
});

it('ne propose ni une serrure, ni un appareil déjà là ou parti', () => {
  const thing = (ieee: string, more: Partial<ZigbeeThing> = {}) => ({ ieee, limit: 'none', deviceId: null, gone: false, ...more }) as ZigbeeThing;
  const home = { devices: [thing('a'), thing('b', { limit: 'refused' }), thing('c', { deviceId: 'x' }), thing('d', { gone: true })] } as Home;
  expect(addable(home).map((d) => d.ieee)).toEqual(['a']);
});
