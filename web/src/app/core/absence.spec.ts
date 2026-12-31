import { Absence, absenceLines, pastText } from './absence';
import { Alert } from './alerts';
import { Vocabulary } from './catalog';

describe('absence', () => {
  const words = new Vocabulary([
    { code: 'temperature', kind: 'measure', name: 'Température', unit: '°C', decimals: 1, alert: false },
    { code: 'window_open', kind: 'event', name: 'Fenêtre ouverte', unit: null, decimals: 0, alert: false },
  ]);
  const at = (day: number, hour: number, minute = 0) => new Date(2026, 11, day, hour, minute).toISOString();
  const now = Date.parse(at(30, 8));

  it("dit l'heure seule aujourd'hui, « hier » la veille, la date au-delà", () => {
    expect(pastText(at(30, 7, 52), now)).toBe('07:52');
    expect(pastText(at(29, 23, 59), now)).toBe('hier, 23:59');
    expect(pastText(at(28, 23, 59), now)).toBe('28/12/2026 23:59');
  });

  it('écrit une ligne par sujet, sans affirmer une cause', () => {
    const absence: Absence = {
      from: at(29, 8), to: at(30, 8), others: 0,
      outages: [{ placeName: 'Maison', outage: {
        id: 'o', since: at(29, 14, 2), endedAt: at(29, 14, 47), devices: [1, 2, 3].map((n) => ({ id: `${n}`, name: `${n}` })), total: 3, whole: true, cause: 'network',
      } }],
      alerts: [
        { times: 1, alert: { id: 'a', kind: 'measure', signal: 'temperature', comparison: 'above', threshold: 28, value: 31, deviceId: 'd', deviceName: 'Serre', placeName: 'Jardin', since: at(29, 12), closedAt: at(29, 14), count: 1 } as Alert },
        { times: 4, alert: { id: 'b', kind: 'offline', signal: null, deviceId: 'd', deviceName: 'Cave', placeName: 'Maison', since: at(30, 2), closedAt: at(30, 2, 10), count: 1 } as Alert },
      ],
      failures: [
        { id: 's', scenario: 'Accueil du soir', target: 'Lampe', at: at(29, 19, 12), times: 1, error: "L'appareil n'a pas répondu." },
        { id: 'p', scenario: null, target: 'Salon', at: at(30, 6), times: 1, error: null },
      ],
      events: [{ deviceId: 'd', deviceName: 'Entrée', signal: 'window_open', at: at(30, 7, 52), times: 3, alert: false }],
    };
    expect(absenceLines(absence, () => words, now).map((l) => [l.title, l.detail])).toEqual([
      ["Maison : 3 appareils n'ont pas répondu", "hier, 14:02 · pendant 45 minutes · Sans doute une coupure d'Internet : les cartes n'ont pas redémarré."],
      ['Serre · Température : 31 °C (seuil : 28 °C)', 'Jardin · hier, 12:00 · pendant 2 heures'],
      ['Cave · Hors ligne', 'Maison · 4 fois, la dernière : 02:00 · pendant 10 minutes'],
      ["« Accueil du soir » n'a pas abouti", "hier, 19:12 · Lampe · L'appareil n'a pas répondu."],
      ["Une commande programmée pour « Salon » n'a pas abouti", '06:00'],
      ['Entrée · Fenêtre ouverte', '3 fois, la dernière : 07:52'],
    ]);
  });
});
