import { Question, askedText, closedText } from './questions';
import { runStory, runText, waitingText } from './scenario-runs';
import { Names, ScenarioRun, emptyScenario, emptyStep, lineText, missing, sentence } from './scenarios';

const names = {
  words: () => ({ order: () => undefined, name: (code: string) => code, lasting: () => [] }), device: () => undefined,
  house: () => 'Maison', person: (id: string) => ({ camille: 'Camille', me: 'moi' })[id],
} as unknown as Names;
const ask = { ...emptyStep(), ask: { people: null, text: 'Je baisse le chauffage ?', minutes: 15 } };
const night = { ...emptyStep(), mode: { placeId: 'p', mode: 'night' as const } };
const draft = { ...emptyScenario(), name: 'Départ', kind: 'mode' as const, placeId: 'p', state: 'away', comparison: null, steps: [ask, night] };
const at = new Date(2026, 11, 31, 18, 12).toISOString();
const until = new Date(2026, 11, 31, 18, 27).toISOString();
const run = (changes: Partial<ScenarioRun>, answer: { yes: boolean | null; by: string | null } = { yes: null, by: null }): ScenarioRun =>
  ({ at, back: false, result: 'stopped', steps: [{ deviceId: null, type: '', commandId: null, error: null, told: ['me', 'camille'], ask: { minutes: 15, ...answer } }], ...changes });

describe('une question', () => {
  it('se lit dans la phrase du scénario, avec sa suite', () => {
    expect(sentence(draft, names)).toContain('alors demander à tout le lieu : « Je baisse le chauffage ? » ; si Oui : ');
    expect(lineText({ ...ask, ask: { ...ask.ask, people: ['me'] } }, draft, names)).toBe('me demander : « Je baisse le chauffage ? »');
    expect(missing(draft, names)).toEqual([]);
    expect(missing({ ...draft, steps: [ask] }, names)).toEqual(['la suite, si la réponse est Oui']);
  });

  it('dit au journal qui a répondu, et pourquoi rien n’est parti', () => {
    expect(runText(run({ result: 'waiting', nextAt: until }), names)).toBe('une réponse est attendue avant 18:27');
    expect(runText(run({}), names)).toBe("personne n'a répondu à temps");
    expect(runText(run({}, { yes: false, by: 'camille' }), names)).toBe('Camille a répondu Non');
    const refused = run({ why: { kind: 'pause', met: false } }, { yes: true, by: 'me' });
    expect(runText(refused, names)).toBe('vous avez répondu Oui, mais les automatismes étaient en pause');
    expect(runStory(refused, names).items.at(-1)).toMatchObject({ mark: 'no', title: 'Demander à moi et Camille' });
    expect(waitingText({ id: 'r', scenarioId: 's', name: 'Départ', nextAt: until, next: [night], asking: true }, [{ ...draft, id: 's' }], names, 0))
      .toBe('Attend une réponse avant 18:27. Si Oui : passer « Maison » en « Nuit »');
  });

  it('dit le temps qui reste, puis ce que la réponse a donné', () => {
    const question = { place: 'Maison', at, expiresAt: until, state: 'open', by: null, run: run({}) } as unknown as Question;
    expect(askedText(question, Date.parse(at) + 90_000)).toBe('Maison, 18:12 · encore 14 minutes');
    expect(closedText({ ...question, state: 'yes', by: 'Camille', run: run({ result: 'done' }) }, names)).toMatchObject({ title: 'Camille a répondu Oui', detail: "C'est fait." });
    expect(closedText({ ...question, state: 'expired' }, names).detail).toBe("Rien n'a été fait.");
  });
});
