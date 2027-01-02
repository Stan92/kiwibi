import { Gap, gapCause, keptText } from './gaps';

describe('Ce qui manque', () => {
  it('dit combien de temps un boîtier garde ses mesures', () => {
    expect(keptText(20160 * 30)).toBe('Si Internet est coupé, ce boîtier garde 7 jours de mesures.');
    expect(keptText(20160 * 5)).toContain('garde 28 heures');
    expect(keptText(2880 * 5)).toContain('garde 4 heures');
  });

  it('explique un trou par la mémoire pleine du boîtier', () => {
    const gap: Gap = { since: '2027-01-02T10:00:00Z', until: '2027-01-03T10:00:00Z', ongoing: false, cause: 'boxFull' };
    expect(gapCause(gap, true)).toContain('La mémoire du boîtier était pleine');
  });
});
