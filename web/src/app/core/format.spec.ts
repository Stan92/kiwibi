import { ago, periodOf } from './format';

describe('format', () => {
  it('dit depuis quand', () => {
    const now = Date.parse('2026-12-17T12:00:00Z');
    const before = (seconds: number) => ago(new Date(now - seconds * 1000).toISOString(), now);
    expect(before(-3)).toBe("à l'instant");
    expect(before(12)).toBe('il y a 12 s');
    expect(before(119)).toBe('il y a 1 min');
    expect(before(7200)).toBe('il y a 2 h');
    expect(before(200_000)).toBe('il y a 2 j');
    expect(ago(null, now)).toBe('jamais');
  });
});

describe('période', () => {
  it('va du début du premier jour au début du lendemain du dernier', () => {
    expect(periodOf('2026-12-17', '2026-12-18')).toEqual({
      from: new Date(2026, 11, 17).toISOString(), to: new Date(2026, 11, 19).toISOString(),
    });
  });

  it('passe la fin du mois, et ne limite rien sans jour', () => {
    expect(periodOf('', '2026-12-31')).toEqual({ to: new Date(2027, 0, 1).toISOString() });
    expect(periodOf('2026-12-17', '')).toEqual({ from: new Date(2026, 11, 17).toISOString() });
    expect(periodOf('', '')).toEqual({});
  });
});
