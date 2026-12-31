import { TestBed } from '@angular/core/testing';
import { endOf, hoursText, passAddress, periodText } from './passes';
import { provideTestTranslation } from './translation';

describe('accès de passage', () => {
  beforeEach(() => TestBed.configureTestingModule({ providers: [provideTestTranslation()] }));

  it('garde le code après le dièse : il ne part pas au serveur', () => {
    expect(passAddress('abc', 'https://exemple.fr')).toBe('https://exemple.fr/pass#abc');
  });

  it('finit à la même heure, un jour ou une semaine plus tard', () => {
    const now = new Date(2026, 11, 31, 20, 0, 42);
    expect(endOf('day', now)).toEqual(new Date(2027, 0, 1, 20, 0));
    expect(endOf('week', now)).toEqual(new Date(2027, 0, 7, 20, 0));
    expect(now.getSeconds()).toBe(42);
  });

  it('dit quand il vaut', () => {
    const pass = { phase: 'open' as const, startsAt: '2026-12-31T10:00', endsAt: '2027-01-07T20:00', hourFrom: '08:00', hourTo: '18:30' };
    expect(periodText(pass)).toBe("Jusqu'au jeudi 7 janvier à 20:00, de 08:00 à 18:30");
    expect(periodText({ ...pass, phase: 'upcoming', hourFrom: null })).toBe('Du jeudi 31 décembre à 10:00 au jeudi 7 janvier à 20:00');
    expect(periodText({ ...pass, phase: 'ended' })).toBe('Terminé jeudi 7 janvier à 20:00');
    expect(hoursText(null, null)).toBe('');
  });
});
