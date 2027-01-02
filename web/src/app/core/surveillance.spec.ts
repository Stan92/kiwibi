import { TestBed } from '@angular/core/testing';
import { Surveillance, overnight, pauseBands, surveillanceReason, surveillanceState } from './surveillance';
import { provideTestTranslation } from './translation';

const at = (pausedSince: string | null, change: string | null, more: Partial<Surveillance> = {}): Surveillance =>
  ({ modes: ['away', 'vacation'], rest: 'hours', hours: [], leaveMinutes: 2, pausedSince, change, mode: 'present', ...more });

describe('surveillance', () => {
  beforeEach(() => TestBed.configureTestingModule({ providers: [provideTestTranslation()] }));

  it('dessine la semaine, la nuit du dimanche comprise', () => {
    const week = pauseBands([{ days: '7', from: '18:00', to: '06:00' }, { days: '2', from: '06:00', to: '12:00' }, { days: '2', from: '12:00', to: '18:00' }]);
    expect(week[6]).toEqual([{ left: 75, width: 25 }]);
    expect(week[0]).toEqual([{ left: 0, width: 25 }]);
    expect(week[1]).toEqual([{ left: 25, width: 50 }]);   // bout à bout : une seule
    expect(pauseBands([{ days: '3', from: '00:00', to: '00:00' }])[2]).toEqual([{ left: 0, width: 100 }]);
    expect([overnight({ days: '1', from: '22:00', to: '07:00' }), overnight({ days: '1', from: '07:00', to: '00:00' })]).toEqual([true, false]);
  });

  it("dit l'état et sa raison", () => {
    const now = new Date(2027, 0, 5, 10, 0);
    expect(surveillanceState(at('x', new Date(2027, 0, 5, 22, 0).toISOString()), now)).toBe("En pause jusqu'à 22:00");
    expect(surveillanceState(at(null, new Date(2027, 0, 9, 9, 0).toISOString()), now)).toBe("Surveille jusqu'à samedi, 09:00");
    expect(surveillanceReason(at('x', null))).toContain('elle surveillerait');
    expect(surveillanceReason(at('x', null, { mode: null }))).not.toContain('elle surveillerait');
    expect(surveillanceReason(at(null, null, { mode: 'away' }))).toContain('quelle que soit');
    expect(surveillanceReason(at(null, null, { mode: null, rest: 'pause' }))).toContain('sans eux');
  });
});
