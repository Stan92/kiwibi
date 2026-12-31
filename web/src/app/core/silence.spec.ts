import { TestBed } from '@angular/core/testing';
import { Alert, alertSubject, alertText, ruleText } from './alerts';
import { Vocabulary } from './catalog';
import { awayText, earliest, isAway, pastSilencesText, thisEvening } from './silence';
import { provideTestTranslation } from './translation';

const hours = (from: string, to: string) => ({ from, to, timeZone: 'Europe/Paris', signs: [] });
const words = {} as Vocabulary;
const condition = { signal: null, comparison: null, threshold: null };

describe('aucun signe', () => {
  beforeEach(() => TestBed.configureTestingModule({ providers: [provideTestTranslation()] }));

  it('se dit avec ses heures', () => {
    const said = (from: string, to: string) => ruleText({ ...condition, kind: 'silence', minutes: 240, silence: hours(from, to) }, words);
    expect(said('08:00', '21:00')).toBe('Aucun signe pendant 4 heures, entre 08:00 et 21:00');
    expect(said('00:00', '00:00')).toBe('Aucun signe pendant 4 heures, jour et nuit');
  });

  it("annonce l'heure la plus tôt d'un message", () => {
    expect(earliest(hours('08:00', '21:00'), 240)).toBe('12:00');
    expect(earliest(hours('22:00', '06:00'), 180)).toBe('01:00');
    expect(earliest(hours('08:00', '12:00'), 240)).toBeNull();
    expect(earliest(hours('08:00', '08:00'), 240)).toBeNull();
    expect(earliest(hours('', '21:00'), 240)).toBeNull();
  });

  it('dit ce que la règle aurait fait', () => {
    expect(pastSilencesText({ longest: 190, times: 0, days: 14 }))
      .toBe("Ces 14 derniers jours, le plus long silence aux heures surveillées a duré 3 h 10. Cette règle n'aurait jamais prévenu.");
    expect(pastSilencesText({ longest: 300, times: 2, days: 5 })).toContain('Cette règle aurait prévenu 2 fois.');
  });

  it("ne confond pas « aucun signe » et « on ne sait pas », et parle du lieu", () => {
    const alert = { ...condition, kind: 'silence', deviceName: 'Carte du couloir', placeName: 'Chez Mamie', elementName: 'Cuisine', count: 0 } as Alert;
    expect(alertText(alert, words)).toBe('Aucun signe. Le dernier : Cuisine');
    expect(alertText({ ...alert, blind: true }, words)).toContain('Cela ne dit rien de la personne');
    expect(alertSubject(alert)).toBe('Chez Mamie');
    expect(alertSubject({ ...alert, kind: 'offline' })).toBe('Carte du couloir');
  });

  it('« Personne à la maison » ne vaut que jusqu\'au retour', () => {
    const now = new Date(2026, 11, 30, 15);
    expect(isAway(new Date(2026, 11, 31, 7).toISOString(), now)).toBe(true);
    expect(isAway(new Date(2026, 11, 30, 14).toISOString(), now)).toBe(false);
    expect(isAway(null, now)).toBe(false);
    expect(awayText(new Date(2026, 11, 31, 7).toISOString(), now)).toBe('Personne à la maison. Retour : Demain à 07:00');
    expect(thisEvening(now)?.getHours()).toBe(19);
    expect(thisEvening(new Date(2026, 11, 30, 18, 30))).toBeNull();
  });
});
