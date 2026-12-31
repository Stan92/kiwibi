import { PlaceMode, isEmpty, modeDetail, originText } from './modes';

const at = (changes: Partial<PlaceMode>): PlaceMode =>
  ({ placeId: 'p', placeName: 'Maison', enabled: true, mode: 'present', since: null, until: null, origin: null, by: null, settings: null, ...changes });

describe('mode de la maison', () => {
  const now = new Date(2026, 11, 31, 18, 0);

  it('dit depuis quand, par qui et jusqu’à quand', () => {
    const since = new Date(2026, 11, 31, 12, 5).toISOString();
    expect(modeDetail(at({ since }), now)).toBe('Depuis 12:05');
    expect(modeDetail(at({ since, origin: 'person', by: 'Camille' }), now)).toBe('Depuis 12:05 · par Camille');
    const until = new Date(2027, 0, 9, 18, 0).toISOString();
    expect(modeDetail(at({ mode: 'vacation', since, until, origin: 'scenario' }), now)).toBe("Depuis 12:05 · par un automatisme · Jusqu'au samedi 9 janvier, 18:00");
    expect(originText('person', null)).toBe('par une personne partie');
  });

  it('seule une maison vide a une date de retour', () => {
    expect((['present', 'away', 'night', 'vacation'] as const).filter(isEmpty)).toEqual(['away', 'vacation']);
  });
});
