import { Timetable, comingText, resultText, timetableText } from './schedules';

const at = (changes: Partial<Timetable>): Timetable => ({ date: null, days: '', time: '22:00', timeZone: 'Europe/Paris', ...changes });

describe('commande programmée', () => {
  it('dit quand elle part, et le fuseau seulement s’il n’est pas celui du navigateur', () => {
    expect(timetableText(at({ days: '1234567' }), 'Europe/Paris')).toBe('Tous les jours à 22:00');
    expect(timetableText(at({ days: '17' }), 'Europe/Paris')).toBe('lun, dim à 22:00');
    expect(timetableText(at({ date: '2026-12-24' }), 'Europe/Paris')).toBe('jeudi 24 décembre 2026 à 22:00');
    expect(timetableText(at({ days: '1' }), 'America/New_York')).toBe('lun à 22:00 (Europe/Paris)');
  });

  it('dit la prochaine fois comme on la dirait', () => {
    const now = new Date(2026, 11, 30, 23, 50);
    expect(comingText(new Date(2026, 11, 30, 23, 55), now)).toBe("Aujourd'hui à 23:55");
    expect(comingText(new Date(2026, 11, 31, 6, 30), now)).toBe('Demain à 06:30');
    expect(comingText(new Date(2027, 0, 2, 8, 0), now)).toBe('Samedi 2 janvier à 08:00');
  });

  it('suit le soleil', () => {
    const sun = (changes: Partial<Timetable>) => timetableText(at({ days: '1234567', time: '', ...changes }), 'Europe/Paris');
    expect(sun({ sun: 'set', sunOffset: 0 })).toBe('Tous les jours, au coucher du soleil');
    expect(sun({ sun: 'rise', sunOffset: -15 })).toBe('Tous les jours, 15 minutes avant le lever du soleil');
    expect(sun({ sun: 'set', sunOffset: 90 })).toBe('Tous les jours, 1 h 30 après le coucher du soleil');
  });

  it('dit ce qu’il en a été, avec la raison quand elle est connue', () => {
    expect(resultText({ waiting: false, lastResult: null, lastError: null })).toBeNull();
    expect(resultText({ waiting: true, lastResult: 'done', lastError: null })).toContain('En attente');
    expect(resultText({ waiting: false, lastResult: 'failed', lastError: 'Trop chaud' })).toBe('Non aboutie : Trop chaud');
    expect(resultText({ waiting: false, lastResult: 'offline', lastError: null })).toContain('hors ligne');
  });
});
