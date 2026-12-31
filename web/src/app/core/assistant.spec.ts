import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { RuleChanges, RuleDraft } from './alerts';
import { Assistant, Proposal, Source, deviceIn, linkOf, turnOf, turnsOf } from './assistant';

const source = (changes: Partial<Source>): Source => ({ kind: 'device', label: 'Serre', deviceId: 'a b', metric: null, hours: null, ...changes });
const rule: RuleDraft = {
  name: 'Température, Serre', placeId: 'p', deviceId: null, kind: 'measure', signal: 'temperature', comparison: 'below', threshold: 5, minutes: 0,
};
const card = (id: string): Proposal => ({ id, state: 'pending', rule, command: null, target: 'Serre', devices: [], same: null, change: null, scenario: null });
const lines = (...all: object[]) => all.map((line) => JSON.stringify(line) + '\n').join('');

describe('la réponse au fil de l’eau', () => {
  it('se lit même coupée au milieu d’une ligne', () => {
    const received = lines({ type: 'reading', tool: 'list_devices' }, { type: 'text', text: 'Il fait ' }) + '{"type":"te';
    expect(turnOf('?', received)).toMatchObject({ text: 'Il fait ', reading: null, done: false });
  });

  it('oublie ce qui était écrit avant une lecture', () => {
    const received = lines({ type: 'text', text: 'Je regarde.' }, { type: 'reading', tool: 'list_events' });
    expect(turnOf('?', received)).toMatchObject({ text: '', reading: 'list_events' });
  });

  it('finit avec ses preuves, ou avec une erreur', () => {
    const done = { type: 'done', conversation: 'c1', title: '?', provider: 'openai', sources: [source({})], proposals: [card('p1')] };
    expect(turnOf('?', lines({ type: 'text', text: 'Oui.' }, done))).toMatchObject({ done: true, conversation: 'c1', provider: 'openai', sources: [source({})], proposals: [card('p1')] });
    expect(turnOf('?', lines({ type: 'error', message: 'Trop long.' }))).toMatchObject({ done: true, error: 'Trop long.' });
  });

  it('garde le fichier et l\'e-mail remis par Kiwa', () => {
    const file = { id: 'f1', kind: 'excel', name: 'Kiwibi - Serre - 2026-12-26.xlsx', rows: 12, sentTo: null, sent: false, attached: false, available: true };
    const mail = { id: 'm1', kind: 'mail', name: 'Températures', rows: 0, sentTo: 'moi@exemple.fr', sent: true, attached: true, available: false };
    const done = { type: 'done', conversation: 'c1', title: '?', provider: 'openai', sources: [], proposals: [], outputs: [file, mail] };
    expect(turnOf('?', lines(done)).outputs).toEqual([file, mail]);
    expect(turnOf('?', lines({ ...done, outputs: undefined })).outputs).toEqual([]);
  });
});

it('range les messages gardés par question, même si la première a été oubliée', () => {
  const turns = turnsOf([
    { text: 'Réponse orpheline', provider: 'openai', sources: [], proposals: [] },
    { text: 'Un ?', provider: null, sources: [], proposals: [] },
    { text: 'Un.', provider: 'anthropic', sources: [source({})], proposals: [card('p1')] },
  ]);
  expect(turns).toHaveLength(1);
  expect(turns[0]).toMatchObject({ question: 'Un ?', text: 'Un.', provider: 'anthropic', proposals: [card('p1')], done: true });
});

it('mène à la page où vérifier', () => {
  expect(linkOf(source({ kind: 'measure', metric: 'temperature', hours: 168 }))).toEqual({
    path: ['/devices', 'a b'], query: { tab: 'measures', metric: 'temperature', hours: 168 },
  });
  expect(linkOf(source({ kind: 'events' })).query).toEqual({ tab: 'journal' });
  expect(linkOf(source({ kind: 'events', deviceId: null })).path).toEqual(['/dashboard']);
  expect(linkOf(source({ kind: 'alerts', deviceId: null })).path).toEqual(['/alerts']);
  expect(linkOf(source({ kind: 'places', deviceId: null })).path).toEqual(['/places']);
  expect(linkOf(source({ kind: 'signIns', deviceId: null })).path).toEqual(['/sign-ins']);
  expect(linkOf(source({ kind: 'automations', deviceId: null })).path).toEqual(['/automations']);
  expect(linkOf(source({ kind: 'photos', deviceId: 'cam' }))).toEqual({ path: ['/devices', 'cam'], query: { tab: 'photos' } });
});

it('reconnaît l’appareil dont la page est ouverte', () => {
  expect(deviceIn('/devices/a%20b?tab=journal')).toBe('a b');
  expect(deviceIn('/devices')).toBeNull();
  expect(deviceIn('/alerts')).toBeNull();
});

describe('Assistant', () => {
  const setUp = () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), Assistant] });
    return { assistant: TestBed.inject(Assistant), server: TestBed.inject(HttpTestingController) };
  };
  const settle = () => new Promise((resolve) => setTimeout(resolve));

  it('crée la règle d’une fiche, même pendant une autre question', async () => {
    const { assistant, server } = setUp();
    const opened = assistant.open('c1');
    server.expectOne('/api/ai/conversations/c1').flush([
      { text: 'Un ?', provider: null, sources: [], proposals: [] },
      { text: 'Un.', provider: 'openai', sources: [], proposals: [card('p1'), card('p2')] },
    ]);
    await opened;
    const asked = assistant.ask('Deux ?', null);

    const accepted = assistant.accept('p1', { ...rule, threshold: 7 });
    const request = server.expectOne('/api/ai/proposals/p1/accept');
    expect(request.request.body.rule.threshold).toBe(7);
    request.flush({ ...card('p1'), state: 'accepted', rule: { ...rule, threshold: 7 }, target: 'Cave' });
    await accepted;
    const dismissed = assistant.dismiss('p2');
    server.expectOne('/api/ai/proposals/p2/dismiss').flush(null);
    await dismissed;
    server.expectOne('/api/ai/questions').flush(lines(
      { type: 'text', text: 'Deux.' }, { type: 'done', conversation: 'c1', title: 'Un ?', provider: 'openai', sources: [], proposals: [] }));
    await asked;

    const [first, second] = assistant.turns();
    expect(first.proposals).toMatchObject([{ state: 'accepted', target: 'Cave', rule: { threshold: 7 } }, { state: 'dismissed', target: 'Serre' }]);
    expect(second.text).toBe('Deux.');
    expect(TestBed.inject(RuleChanges).count()).toBe(1);
  });

  it('poursuit la même conversation', async () => {
    const { assistant, server } = setUp();
    const first = assistant.ask('Un ?', 'd1');
    expect(assistant.busy()).toBe(true);
    const request = server.expectOne('/api/ai/questions');
    expect(request.request.body).toMatchObject({ question: 'Un ?', device: 'd1', conversation: null });
    request.flush(lines({ type: 'text', text: 'Un.' }, { type: 'done', conversation: 'c1', title: 'Un ?', provider: 'openai', sources: [], proposals: [] }));
    await first;
    expect(assistant.busy()).toBe(false);

    void assistant.ask('Deux ?', null);
    expect(server.expectOne('/api/ai/questions').request.body.conversation).toBe('c1');
    expect(assistant.turns().map((t) => t.question)).toEqual(['Un ?', 'Deux ?']);
  });

  it('montre le refus expliqué par le serveur', async () => {
    const { assistant, server } = setUp();
    const asking = assistant.ask('Un ?', null);
    server.expectOne('/api/ai/questions').flush('{"detail":"Plafond atteint."}', { status: 429, statusText: 'Too Many Requests' });
    await asking;
    await settle();
    expect(assistant.turns()[0]).toMatchObject({ error: 'Plafond atteint.', done: true });
    expect(assistant.busy()).toBe(false);
  });

  it('dit qu’une réponse a été coupée', async () => {
    const { assistant, server } = setUp();
    const asking = assistant.ask('Un ?', null);
    server.expectOne('/api/ai/questions').flush(lines({ type: 'text', text: 'Il fait' }));
    await asking;
    expect(assistant.turns()[0]).toMatchObject({ text: 'Il fait', done: true });
    expect(assistant.turns()[0].error).toContain('coupée');
  });
});
