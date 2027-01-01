import { Alert, Outage, alertText, delayText, outageCause, outageTitle, ruleText } from './alerts';
import { Vocabulary } from './catalog';

describe('alertes', () => {
  const words = new Vocabulary([
    { code: 'temperature', kind: 'measure', name: 'Température', unit: '°C', decimals: 1, alert: false },
    { code: 'motion', kind: 'event', name: 'Mouvement', unit: null, decimals: 0, alert: false },
  ]);
  const alert = (values: Partial<Alert>) =>
    ({ kind: 'offline', signal: null, comparison: null, threshold: null, value: null, count: 1, ...values }) as Alert;

  it('écrit un délai en clair', () => {
    expect([1, 5, 60, 90, 120, 1440].map(delayText)).toEqual(['1 minute', '5 minutes', '1 heure', '1 h 30', '2 heures', '24 heures']);
  });

  it('dit une variation, et où la mesure en est restée', () => {
    const rise = { kind: 'change', signal: 'temperature', comparison: 'above', threshold: 3, minutes: 60 } as const;
    expect(ruleText(rise, words)).toBe('Température qui monte de 3 °C en 1 heure');
    expect(ruleText({ ...rise, comparison: 'below' }, words)).toBe('Température qui baisse de 3 °C en 1 heure');
    const open = alert({ ...rise, before: -18.2, value: -14.1 });
    expect(alertText(open, words)).toBe('Température : -18,2 °C → -14,1 °C en moins de 1 heure');
    expect(alertText({ ...open, closedAt: '2026-12-30T15:10:00Z', value: -13.8 }, words)).toBe('Température : ne monte plus, -13,8 °C à la fin');
  });

  it("dit la fin d'une batterie", () => {
    expect(ruleText({ kind: 'battery', signal: 'battery', comparison: null, threshold: null, minutes: 120 }, words)).toBe('Batterie vide dans moins de 2 heures');
    expect(alertText(alert({ kind: 'battery', signal: 'battery', minutes: 1440 }), words)).toBe('Batterie vide dans moins de 24 heures');
  });

  it('ne donne une cause à une coupure que si les cartes la laissent penser', () => {
    const cut: Outage = { id: 'o', since: '', endedAt: null, devices: [1, 2, 3].map((n) => ({ id: `${n}`, name: `${n}` })), total: 3, whole: true, cause: 'unknown' };
    expect(outageTitle(cut, 'Maison')).toBe('Maison : 3 appareils ne répondent plus');
    expect(outageCause(cut)).toContain('Internet ou le courant');
    expect(outageCause({ ...cut, whole: false })).toBe('');
    expect(outageCause({ ...cut, whole: false, total: 5 })).toBe('3 appareils sur 5 dans ce lieu.');
    const back = { ...cut, endedAt: 'x' };
    expect(outageTitle(back, 'Maison')).toBe("Maison : 3 appareils n'ont pas répondu");
    expect(outageCause(back)).toBe('');
    expect(outageCause({ ...back, cause: 'power' })).toContain('coupure de courant');
    expect(outageCause({ ...back, cause: 'network' })).toContain("coupure d'Internet");
  });

  it('décrit une règle avec les mots du catalogue', () => {
    expect(ruleText({ kind: 'offline', signal: null, comparison: null, threshold: null, minutes: 10 }, words))
      .toBe('Hors ligne depuis plus de 10 minutes');
    expect(ruleText({ kind: 'measure', signal: 'temperature', comparison: 'above', threshold: 30, minutes: 0 }, words))
      .toBe('Température au-dessus de 30 °C');
    expect(ruleText({ kind: 'measure', signal: 'temperature', comparison: 'below', threshold: 4.5, minutes: 60 }, words))
      .toBe('Température au-dessous de 4,5 °C pendant plus de 1 heure');
    expect(ruleText({ kind: 'online', signal: null, comparison: null, threshold: null, minutes: 0 }, words)).toBe('Dès son arrivée en ligne');
    expect(ruleText({ kind: 'online', signal: null, comparison: null, threshold: null, minutes: 90 }, words))
      .toBe("De retour en ligne après plus de 1 h 30 d'absence");
    expect(ruleText({ kind: 'event', signal: 'motion', comparison: null, threshold: null, minutes: 0 }, words))
      .toBe("Mouvement : dès que c'est signalé");
  });

  it('décrit une alerte', () => {
    expect(alertText(alert({}), words)).toBe('Hors ligne');
    expect(alertText(alert({ kind: 'measure', signal: 'temperature', comparison: 'above', threshold: 30, value: 35.25 }), words))
      .toBe('Température : 35,3 °C (seuil : 30 °C)');
    expect(alertText(alert({ kind: 'online' }), words)).toBe('En ligne');
    expect(alertText(alert({ kind: 'event', signal: 'motion' }), words)).toBe('Mouvement');
    expect(alertText(alert({ kind: 'event', signal: 'motion', count: 3 }), words)).toBe('Mouvement, 3 fois');
  });

  it('décrit un état qui dure avec les mots de la carte', () => {
    const doors = new Vocabulary([], [], [{
      kind: 'door', name: 'Porte', group: null, orders: [], states: [
        { code: 'contact', name: 'Contact', kind: 'choice', unit: null, alert: false, choices: [{ code: 'open', name: 'Ouverte' }, { code: 'closed', name: 'Fermée' }] },
        { code: 'battery', name: 'Pile', kind: 'number', unit: '%', alert: false, choices: [] },
        { code: 'battery_low', name: 'Pile à remplacer', kind: 'switch', unit: null, alert: true, choices: [] },
      ],
    }]);
    expect(doors.lasting().map((s) => s.code)).toEqual(['door.contact', 'door.battery_low']);
    const open = { kind: 'state' as const, signal: 'door.contact', state: 'open', comparison: null, threshold: null };
    expect(ruleText({ ...open, minutes: 10 }, doors)).toBe('Contact : Ouverte pendant plus de 10 minutes');
    expect(ruleText({ ...open, minutes: 0, elementName: 'Entrée' }, doors)).toBe('Entrée : Ouverte');
    expect(alertText(alert({ ...open, elementName: 'Entrée' }), doors)).toBe('Entrée : Ouverte');
    expect(alertText(alert({ ...open, signal: 'door.battery_low', state: 'on', elementName: 'Cave' }), doors)).toBe('Cave : Pile à remplacer (oui)');
  });

  it('donne les mesures et les événements du catalogue', () => {
    expect(words.list('measure').map((s) => s.code)).toEqual(['temperature']);
    expect(words.list('event').map((s) => s.code)).toEqual(['motion']);
  });
});
