import { Order, Signal, Vocabulary } from './catalog';
import { Automations, Names, ScenarioCondition, ScenarioDevice, ScenarioDraft, ScenarioRunStep, conditionText, draftOf, emptyScenario, emptyStep, hoursText, launching, lineText, messagePreview, missing, namesOf, returnText, sentence, stoppedWithout } from './scenarios';
import { ScenarioTrial, lastText, runStory, runText, trialStory, waitingText } from './scenario-runs';

const signal = (code: string, kind: Signal['kind'], name: string, unit: string | null = null): Signal => ({ code, kind, name, unit, decimals: 1, alert: false });
const order = (code: string, name: string, kind: 'switch' | 'text'): Order => ({
  code, name, warning: null, parameters: [{ code: 'value', name: 'Valeur', kind, required: true, min: null, max: 100, choices: [], unit: null }],
});
const words = new Vocabulary([signal('humidity', 'measure', 'Humidité', '%'), signal('motion', 'event', 'Mouvement')],
  [order('switch', 'Marche', 'switch'), order('message', 'Message', 'text')]);
const device = (id: string, name: string): ScenarioDevice =>
  ({ id, name, placeId: 'p', online: true, capabilities: [], state: {}, metrics: ['humidity'], contractAt: null, elements: [], kind: { category: 'other', icon: 'bi-cpu', color: 'other' } });
const devices = [device('cave', 'Capteur cave'), device('fan', 'Ventilateur')];
const names: Names = { words: () => words, device: (id) => devices.find((d) => d.id === id) };

const turn = (value: string, deviceId = 'fan') => ({ deviceId, type: 'switch', data: { value } });
const cellar: ScenarioDraft = {
  name: 'Aérer la cave', deviceId: 'cave', kind: 'measure', signal: 'humidity', comparison: 'above', threshold: 70, minutes: 5,
  only: { days: '1234567', from: '08:00', to: '22:00', timeZone: 'Europe/Paris' }, steps: [turn('on')], after: { threshold: 60, step: turn('off') }, enabled: true,
};

describe('scénario', () => {
  it('se lit en une phrase', () => {
    expect(sentence(cellar, names)).toBe(
      'quand « Capteur cave » : humidité au-dessus de 70\u00a0% depuis 5 minutes (tous les jours, de 08:00 à 22:00), alors Ventilateur, marche : Activé.'
      + ' Puis, quand la mesure redescend sous 60\u00a0% : Ventilateur, marche : Désactivé.');
    expect(sentence({ ...cellar, kind: 'event', signal: 'motion', only: null, after: null, steps: [turn('on'), turn('off')] }, names))
      .toBe('quand « Capteur cave » : mouvement, alors Ventilateur, marche : Activé ; Ventilateur, marche : Désactivé.');
    expect(sentence({ ...cellar, kind: 'online', only: null, after: null, minutes: 60 }, names)).toContain("revient en ligne après plus de 1 heure d'absence, alors");
  });

  it('dit ce qui manque', () => {
    expect(missing(cellar, names)).toEqual([]);
    expect(missing(emptyScenario(), names)).toEqual(['le déclencheur', 'une étape']);
    expect(missing({ ...cellar, name: ' ', only: { ...cellar.only!, days: '' }, after: { threshold: 75, step: turn('off') } }, names))
      .toEqual(['le nom', 'les jours ou les heures', "l'étape « Et après »"]);
    // Un seuil à zéro est un seuil ; une valeur vide n'en est pas une.
    expect(conditionText({ ...cellar, threshold: 0 }, names)).toBe('Humidité au-dessus de 0\u00a0%');
    expect(missing({ ...cellar, steps: [turn('')] }, names)).toEqual(['une étape']);
    // L'appareil, ou sa commande, n'existe plus.
    expect(missing({ ...cellar, steps: [turn('on', 'parti')] }, names)).toEqual(['une étape']);
    expect(missing({ ...cellar, steps: [{ ...turn('on'), type: 'radio' }] }, names)).toEqual(['une étape']);
  });

  it('ajoute ce qui doit être vrai ailleurs, et dit ce qui y manque', () => {
    const dry: ScenarioCondition = { deviceId: 'fan', kind: 'measure', signal: 'humidity', comparison: 'below', threshold: 40, state: null, element: null };
    const draft = { ...cellar, only: null, after: null, minutes: 0, conditions: [dry] };
    expect(sentence(draft, names)).toBe(
      'quand « Capteur cave » : humidité au-dessus de 70\u00a0%, seulement si « Ventilateur » : humidité au-dessous de 40\u00a0%, alors Ventilateur, marche : Activé.');
    expect(missing(draft, names)).toEqual([]);
    expect(missing({ ...draft, conditions: [dry, { ...dry, threshold: null }] }, names)).toEqual(["l'étape « Seulement si »"]);
    expect(missing({ ...draft, conditions: [{ ...dry, deviceId: 'parti' }] }, names)).toEqual(["l'étape « Seulement si »"]);
    // Enregistrer un scénario ne perd pas ses conditions.
    expect(draftOf(draft).conditions).toEqual([dry]);
  });

  it('demande un second seuil du bon côté du premier', () => {
    const back = (comparison: 'above' | 'below', threshold: number) => returnText({ ...cellar, comparison, after: { threshold, step: turn('off') } }, names);
    expect(back('above', 60)).toBe('Redescend sous 60\u00a0%');
    expect(back('above', 70)).toBeNull();
    expect(back('below', 80)).toBe('Remonte au-dessus de 80\u00a0%');
    expect(back('below', 60)).toBeNull();
  });

  it('veut deux heures différentes, ou aucune', () => {
    const at = (from: string | null, to: string | null, days = '67') => hoursText({ days, from, to, timeZone: 'Europe/Paris' });
    expect(at(null, null)).toBe('sam, dim');
    expect(at('18:00', '07:00')).toBe('sam, dim, de 18:00 à 07:00');
    expect([at('18:00', null), at('08:00', '08:00'), at(null, null, '')]).toEqual([null, null, null]);
  });

  it('dit ce qu’il en a été d’un départ', () => {
    const run = { at: '2026-12-20T12:00Z', back: false, steps: [{ deviceId: 'fan', type: 'switch', commandId: null, error: "L'appareil est hors ligne." }] };
    expect(runText({ ...run, result: 'done' }, names)).toBe('fait');
    expect(runText({ ...run, result: 'failed' }, names)).toBe("non abouti (Ventilateur : l'appareil est hors ligne)");
    expect(runStory({ ...run, result: 'failed' }, names)).toMatchObject({ mark: 'no', missed: 'fan', items: [{ mark: 'ok' }, { mark: 'no', detail: "L'appareil est hors ligne" }] });
  });

  const wait = (minutes: number) => ({ ...emptyStep(), wait: minutes });

  it('attend avant de faire la suite', () => {
    const draft = { ...cellar, after: null, only: null };
    expect(sentence({ ...draft, steps: [turn('on'), wait(5), turn('off')] }, names)).toMatch(/alors Ventilateur, marche : Activé ; puis, 5 minutes plus tard : Ventilateur, marche : Désactivé\.$/);
    expect(sentence({ ...draft, steps: [wait(60), turn('on')] }, names)).toMatch(/alors 1 heure plus tard : Ventilateur, marche : Activé\.$/);
    expect(missing({ ...draft, steps: [turn('on'), wait(5)] }, names)).toEqual(["la suite, après l'attente"]);
    expect(missing({ ...draft, steps: [turn('on'), wait(0), turn('off')] }, names)).toEqual(['une étape']);
    expect(missing({ ...draft, steps: [wait(1000), turn('on'), wait(1000), turn('off')] }, names)).toEqual(['des attentes plus courtes, 24 heures au plus en tout']);

    const run = { id: 'r', scenarioId: 's', name: 'Cave', nextAt: '2026-12-20T12:05:00Z', asking: false, next: [turn('off')] };
    const at = (time: string) => waitingText(run, [{ ...draft, id: 's' }], names, Date.parse(`2026-12-20T${time}Z`));
    expect(at('12:02:30')).toBe('Dans 3 minutes : Ventilateur, marche : Désactivé');
    expect(at('12:05:01')).toBe('Dans un instant : Ventilateur, marche : Désactivé');
    const told = runStory({ at: '2026-12-20T12:00Z', back: false, result: 'stopped', steps: [{ ...turn('on'), commandId: 'c', error: null }, { deviceId: '', type: '', commandId: null, error: null, wait: 5, again: 2 }] }, names);
    expect(told.items.map((i) => [i.mark, i.title])).toEqual([['ok', 'Le déclencheur est arrivé'], ['ok', 'Ventilateur, marche : Activé'], ['idle', 'Attendre 5 minutes']]);
    expect(told.items[2].detail).toBe("Repartie de zéro 2 fois. Arrêté ici : la suite n'est pas partie");
  });

  it('dit pourquoi rien n’est parti', () => {
    const condition: ScenarioCondition = { deviceId: 'cave', kind: 'measure', signal: 'humidity', comparison: 'below', threshold: 50, state: null, element: null };
    const held = (value: string | null, count = 1) => ({ at: '2026-12-20T12:00Z', lastAt: '2026-12-20T12:40Z', count, back: false, result: 'held' as const, steps: [], why: { kind: 'device' as const, met: false, condition, value } });
    expect(runStory(held('62', 4), names)).toMatchObject({ mark: 'idle', title: 'Pas parti : « Humidité (Capteur cave) » était à : 62\u00a0%', missed: null });
    expect(runStory(held('62', 4), names).when).toContain('4 fois, jusqu’à');
    expect(runStory(held(null), names)).toMatchObject({ missed: 'cave' });
    expect(lastText({ ...held(null), why: { kind: 'night', met: false } }, names)).toMatch(/^Pas parti le .* : il ne faisait pas nuit$/);
    expect(lastText(null, names)).toBe('Jamais parti');
  });

  it('s’essaie sans rien envoyer', () => {
    const draft: ScenarioDraft = { ...cellar, after: null, steps: [turn('on'), wait(5), { ...emptyStep(), message: { people: null, text: 'Fait' } }] };
    const step = { offline: false, people: null, text: null };
    const trial: ScenarioTrial = { leaves: true, listening: true, gates: [{ kind: 'day', met: true }], steps: [step, step, { ...step, people: ['Camille'], text: 'Fait' }], back: null };
    expect(trialStory(trial, draft, names)).toMatchObject({ title: 'Tout partirait', items: [{ mark: 'ok' }, { mark: 'ok' }, { mark: 'ok' }, { mark: 'wait' }, { mark: 'ok', title: 'Prévenir tout le lieu' }] });
    expect(trialStory({ ...trial, steps: [{ ...step, offline: true }, step, { ...step, people: [] }] }, draft, names)).toMatchObject({ title: 'Il partirait, mais pas en entier', reason: "2 étapes n'aboutiraient pas." });
    expect(trialStory({ ...trial, leaves: false, gates: [{ kind: 'night', met: false }] }, draft, names)).toMatchObject({ title: 'Rien ne partirait', reason: 'Il ne fait pas nuit.', items: [{ mark: 'ok' }, { mark: 'no' }, { mark: 'idle' }, { mark: 'idle' }, { mark: 'idle' }] });
  });

  describe('les lumières d’une pièce', () => {
    const living = { placeId: 'p', roomId: 'r' };
    const placed: Names = { ...names, room: ({ roomId }) => (roomId === 'r' ? 'Salon' : roomId ? undefined : 'Maison') };
    const lights = (value: string, room = living) => ({ ...emptyStep(), type: 'lights', data: { lights: value }, room });
    const draft: ScenarioDraft = { ...cellar, only: null, after: null, steps: [lights('off')] };

    it('se disent et se complètent', () => {
      expect(sentence(draft, placed)).toMatch(/, alors éteindre les lumières : Salon\.$/);
      expect(lineText({ ...lights('on'), room: { placeId: 'p', roomId: null } } as never, draft, placed)).toBe('allumer les lumières : Maison');
      // Rien de choisi entre allumer et éteindre ; une pièce supprimée depuis.
      expect(missing({ ...draft, steps: [{ ...lights('off'), data: {} }] }, placed)).toEqual(['une étape']);
      expect(missing({ ...draft, steps: [lights('off', { placeId: 'p', roomId: 'partie' })] }, placed)).toEqual(['une étape']);
    });

    it('se racontent ensemble', () => {
      const room = { ...lights('off'), deviceId: null, commandId: null, error: null, already: ['Applique'] };
      const lamp = (deviceId: string, error: string | null = null) => ({ ...turn('off', deviceId), commandId: 'c', error, room: living });
      const story = (steps: ScenarioRunStep[], result: 'done' | 'sent' | 'failed' = 'done') =>
        runStory({ at: '2026-12-20T12:00Z', back: false, result, steps }, placed).items.slice(1);
      expect(story([room, lamp('fan'), lamp('cave')])).toEqual([
        { mark: 'ok', title: 'Éteindre les lumières : Salon', detail: 'Éteintes : Ventilateur et Capteur cave. Déjà éteintes : Applique' }]);
      expect(story([room, lamp('fan'), lamp('cave', 'La lumière est injoignable.')], 'failed')[0]).toMatchObject({ mark: 'no', detail: expect.stringContaining('« Capteur cave » : la lumière est injoignable') });
      expect(story([room, lamp('fan')], 'sent')[0].mark).toBe('wait');
      expect(story([{ ...room, already: [] }])[0].detail).toBe('Aucune lumière à ce moment-là');
      // L'étape suivante garde sa ligne.
      expect(story([room, lamp('fan'), { ...turn('on'), commandId: 'd', error: null }]).map((i) => i.title)).toEqual(['Éteindre les lumières : Salon', 'Ventilateur, marche : Activé']);
    });

    it('nomment ce qui s’arrête avec leur pièce', () => {
      const all = {
        scenarios: [{ ...draft, id: 's' }, { ...draft, id: 't', enabled: false }],
        schedules: [{ enabled: true, room: living, data: { lights: 'off' }, days: '1234567', date: null, time: '23:00', timeZone: Intl.DateTimeFormat().resolvedOptions().timeZone },
          { enabled: true, room: { placeId: 'p', roomId: null }, data: { lights: 'off' }, days: '1', date: null, time: '23:00', timeZone: 'Europe/Paris' }],
      } as unknown as Automations;
      expect(stoppedWithout('r', all, placed.room)).toEqual(['« Aérer la cave »', 'Éteindre les lumières : Salon (tous les jours à 23:00)']);
    });
  });

  describe('une ambiance', () => {
    const named: Names = { ...names, scene: (id) => (id === 'film' ? 'Soirée film' : undefined) };
    const launch = (scene: string | null) => ({ ...emptyStep(), type: 'scene', scene });
    const draft: ScenarioDraft = { ...cellar, only: null, after: null, steps: [launch('film')] };

    it('se dit et se complète', () => {
      expect(sentence(draft, named)).toMatch(/, alors lancer l'ambiance : Soirée film\.$/);
      expect(missing(draft, named)).toEqual([]);
      expect(missing({ ...draft, steps: [launch(null)] }, named)).toEqual(['une étape']);
      expect(missing({ ...draft, steps: [launch('partie')] }, named)).toEqual(['une étape']);
    });

    it('se raconte en une ligne, même si un appareil n’existe plus', () => {
      const head = { ...launch('film'), deviceId: null, commandId: null, error: null, already: ['Applique'] };
      const part = (deviceId: string, error: string | null = null) => ({ ...turn('off', deviceId), commandId: 'c', error, scene: 'film' });
      const story = (steps: ScenarioRunStep[], result: 'done' | 'failed' = 'done') => runStory({ at: '2026-12-20T12:00Z', back: false, result, steps }, named).items.slice(1);
      expect(story([head, part('fan'), part('fan'), { ...turn('on'), commandId: 'd', error: null }])).toMatchObject([
        { mark: 'ok', title: "Lancer l'ambiance : Soirée film", detail: 'Réglés : Ventilateur. Déjà ainsi : Applique' }, { mark: 'ok', title: 'Ventilateur, marche : Activé' }]);
      const lost = story([head, part('', "Il n'est plus dans ce lieu.")], 'failed');
      expect(lost).toHaveLength(1);
      expect(lost[0]).toMatchObject({ mark: 'no', detail: expect.stringContaining("« appareil supprimé » : il n'est plus dans ce lieu") });
    });

    it('dit ce qui s’arrêtera sans elle', () => {
      const all = {
        scenarios: [{ ...draft, id: 's' }, { ...draft, id: 't', enabled: false }],
        schedules: [{ enabled: true, scene: 'film', data: {}, days: '1234567', date: null, time: '23:00', timeZone: Intl.DateTimeFormat().resolvedOptions().timeZone }],
      } as unknown as Automations;
      expect(launching({ id: 'film', name: 'Soirée film' }, all)).toEqual(['« Aérer la cave »', "Lancer l'ambiance : Soirée film (tous les jours à 23:00)"]);
      expect(launching({ id: 'autre', name: 'Autre' }, all)).toEqual([]);
    });
  });

  it('prévient quelqu’un', () => {
    const people = [{ id: 'c', displayName: 'Camille', placeIds: ['p'] }, { id: 'l', displayName: 'Léo', placeIds: ['p'] }, { id: 'z', displayName: 'Zoé', placeIds: ['ailleurs'] }];
    const named = namesOf({ scenarios: [], schedules: [], devices, people } as unknown as Automations, () => words, 'c');
    const tell = (to: string[] | null, text = 'Il fait {valeur}') => ({ ...emptyStep(), message: { people: to, text } });
    expect(lineText(tell(['c', 'l']), cellar, named)).toBe('prévenir moi et Léo : « Il fait {valeur} »');
    expect(lineText(tell(['c']), cellar, named)).toBe('me prévenir : « Il fait {valeur} »');
    expect(sentence({ ...cellar, steps: [turn('on'), tell(null)], after: null, only: null }, named)).toContain('; prévenir tout le lieu : « Il fait {valeur} ».');
    // Personne, quelqu'un sans accès au lieu, un texte vide, une valeur que ce déclencheur n'a pas.
    expect([lineText(tell([]), cellar, named), lineText(tell(['z']), cellar, named), lineText(tell(null, ' '), cellar, named),
      lineText(tell(null), { ...cellar, kind: 'event', signal: 'motion' }, named)]).toEqual([null, null, null, null]);
    expect(messagePreview('{device} : {valeur}', cellar, named)).toBe('Capteur cave : 70\u00a0%');
    const run = { at: '2026-12-20T12:00Z', back: false, result: 'done' as const, steps: [{ deviceId: '', type: '', commandId: null, error: null, told: ['l', 'c'] }] };
    expect(runText(run, named)).toBe('message préparé pour Léo et moi');
  });

  it('attend la nuit', () => expect(hoursText({ days: '1234567', from: null, to: null, timeZone: 'Europe/Paris', night: true })).toBe('Tous les jours, quand il fait nuit'));

  it('n’envoie que ce qui se règle', () =>
    expect(Object.keys(draftOf({ ...cellar, id: '1', engaged: true } as ScenarioDraft))).not.toContain('engaged'));
});
