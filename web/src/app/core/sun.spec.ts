import { SunDay, nextNight, nextSunTimes } from './sun';

const day = (date: string): SunDay => ({
  day: date, dawn: `${date}T07:08:00+01:00`, rise: `${date}T07:42:00+01:00`, set: `${date}T16:02:00+01:00`, dusk: `${date}T16:37:00+01:00`,
});
// Du mardi 29 décembre 2026 au mardi suivant.
const sun = ['2026-12-29', '2026-12-30', '2026-12-31', '2027-01-01', '2027-01-02', '2027-01-03', '2027-01-04', '2027-01-05'].map(day);
const iso = (dates: Date[]) => dates.map((d) => d.toISOString());
const noon = new Date('2026-12-29T12:00:00+01:00');

describe('soleil', () => {
  it('donne les trois prochaines fois des jours choisis', () => {
    expect(iso(nextSunTimes(sun, { event: 'set', offset: -15 }, { date: null, days: '1234567' }, noon)))
      .toEqual(['2026-12-29T14:47:00.000Z', '2026-12-30T14:47:00.000Z', '2026-12-31T14:47:00.000Z']);
    // Le lever d'aujourd'hui est passé ; seulement les mardis et dimanches.
    expect(iso(nextSunTimes(sun, { event: 'rise', offset: 0 }, { date: null, days: '27' }, noon)))
      .toEqual(['2027-01-03T06:42:00.000Z', '2027-01-05T06:42:00.000Z']);
    expect(nextSunTimes(sun, { event: 'set', offset: 0 }, { date: '2026-12-31', days: '' }, noon)).toHaveLength(1);
  });

  it('ne dit rien les jours où le soleil ne se couche pas', () =>
    expect(nextSunTimes([{ ...sun[0], set: null }], { event: 'set', offset: 0 }, { date: null, days: '1234567' }, noon)).toEqual([]));

  it('trouve la prochaine nuit, qui finit le lendemain', () => {
    expect(nextNight(sun, noon)?.to.toISOString()).toBe('2026-12-30T06:08:00.000Z');
    expect(nextNight([{ ...sun[0], dusk: null }, sun[1]], noon)).toBeNull();
  });
});
