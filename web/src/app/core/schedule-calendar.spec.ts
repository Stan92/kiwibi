import { TestBed } from '@angular/core/testing';
import { provideTestTranslation } from './translation';
import { dayKey, move, partOf, periodOf, startOfWeek, stateText, stateTone } from './schedule-calendar';

describe('calendrier des programmations', () => {
  beforeEach(() => TestBed.configureTestingModule({ providers: [provideTestTranslation()] }));

  it('une semaine va du lundi au dimanche, un mois montre six semaines', () => {
    const thursday = new Date(2026, 11, 24, 15, 0);
    expect(dayKey(startOfWeek(thursday))).toBe('2026-12-21');
    const week = periodOf('week', thursday);
    expect(week.days.map(dayKey)).toEqual(['2026-12-21', '2026-12-22', '2026-12-23', '2026-12-24', '2026-12-25', '2026-12-26', '2026-12-27']);
    expect(dayKey(week.to)).toBe('2026-12-28');
    const month = periodOf('month', thursday);
    expect(month.days.length).toBe(42);
    expect(dayKey(month.from)).toBe('2026-11-30');
    expect(dayKey(periodOf('day', thursday).from)).toBe('2026-12-24');
  });

  it('avance d’un jour, d’une semaine ou d’un mois', () => {
    const day = new Date(2026, 0, 31);
    expect(dayKey(move('day', day, 1))).toBe('2026-02-01');
    expect(dayKey(move('week', day, -1))).toBe('2026-01-24');
    expect(dayKey(move('month', day, 1))).toBe('2026-02-01');
  });

  it('range une heure dans sa bande de la journée', () => {
    const at = (h: number, m = 0) => partOf(new Date(2026, 11, 24, h, m));
    expect([at(0), at(4, 59), at(5), at(11, 59), at(12), at(17, 59), at(18), at(23, 59)])
      .toEqual(['night', 'night', 'morning', 'morning', 'afternoon', 'afternoon', 'evening', 'evening']);
  });

  it('dit l’état d’une fois et sa couleur', () => {
    expect(stateText({ state: 'failed', error: 'Trop chaud' })).toBe('Non aboutie : Trop chaud');
    expect(stateText({ state: 'skip', error: null })).toBe('Sera sautée');
    expect([stateTone('done'), stateTone('offline'), stateTone('refused'), stateTone('paused'), stateTone('coming')])
      .toEqual(['ok', 'warn', 'bad', 'quiet', 'plain']);
  });
});
