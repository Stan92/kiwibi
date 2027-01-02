import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Live } from '../../core/live';
import { Profile } from '../../core/models';
import { Session } from '../../core/session';
import { Toasts } from '../../core/toasts';
import { provideTestTranslation } from '../../core/translation';
import { Visits } from '../../core/visits';
import { Dashboard } from './dashboard';

describe('accueil', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<Dashboard>;
  let page: HTMLElement;

  const noted = signal(0);

  beforeEach(() => {
    localStorage.clear();
    // Absents du navigateur simulé : la largeur reste celle de la fenêtre, et rien n'attend d'être à l'écran.
    for (const name of ['ResizeObserver', 'IntersectionObserver']) vi.stubGlobal(name, class { observe() {} unobserve() {} disconnect() {} });
    noted.set(0);
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]), provideHttpClient(), provideHttpClientTesting(),
        provideTestTranslation(),
        { provide: Live, useValue: { changes: signal(0) } },
        { provide: Visits, useValue: { noted } },
        { provide: Session, useValue: { canManage: () => true, isSuper: () => true, signedIn: () => true, assistance: () => null, profile: signal({} as Profile) } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(Dashboard);
    page = fixture.nativeElement;
  });

  const tick = async () => {
    fixture.detectChanges();
    await new Promise((resolve) => setTimeout(resolve));
    fixture.detectChanges();
  };
  const nothing = { alerts: [], offline: [], batteries: [], scenarios: [] };
  const answer = async (places: object[], home: object, rooms: object[] = [], favorites: object[] = [], scenes: object[] = []) => {
    await tick();
    http.expectOne('/api/places').flush(places);
    http.expectOne((r) => r.url === '/api/catalog').flush({
      signals: [{ code: 'temperature', kind: 'measure', name: 'Température', unit: '°C', decimals: 1, alert: false }],
      orders: [{ code: 'switch', name: 'Marche ou arrêt', group: null, warning: null, parameters: [
        { code: 'state', name: '', kind: 'choice', choices: [{ code: 'on', name: 'Allumer' }, { code: 'off', name: 'Éteindre' }], min: null, max: null, unit: null, required: true },
      ] }],
    });
    http.expectOne('/api/dashboard').flush({ expected: 0, answering: 0, watch: nothing, rooms: [], problems: 0, faults: { count: 0, first: [] }, unusual: [], firstSteps: null, ...home });
    for (let turn = 0; turn < 3; turn++) {
      await tick();
      // Les favoris et les pièces ne sont lus que s'il y a des appareils.
      for (const request of http.match('/api/favorites')) request.flush(favorites);
      for (const request of http.match('/api/modes')) request.flush([]);
      for (const request of http.match('/api/scenes')) request.flush(scenes);
      for (const request of http.match((r) => r.url === '/api/events')) request.flush({ items: [], total: 0, number: 1, size: 3 });
      for (const request of http.match('/api/rooms')) request.flush(rooms);
    }
    await tick();
  };
  const place = (id: string, name: string, devices = 2) => ({ id, name, position: null, devices, offline: 0 });
  const texts = (selector: string) => [...page.querySelectorAll(selector)].map((e) => e.textContent!.replace(/\s+/g, ' ').trim());

  it("ne lit l'absence qu'une fois la visite notée, et l'oublie après « Vu »", async () => {
    await answer([place('p1', 'Maison')], { expected: 2, answering: 2 });
    http.expectNone('/api/me/absence');
    noted.set(1);
    await tick();
    const ago = (hours: number) => new Date(Date.now() - hours * 3_600_000).toISOString();
    http.expectOne('/api/me/absence').flush({
      from: ago(10), to: ago(0), outages: [], alerts: [], others: 2,
      failures: [{ id: 's', scenario: 'Accueil du soir', target: 'Lampe', at: ago(4), times: 1, error: "L'appareil est hors ligne." }], events: [],
    });
    await tick();
    const card = page.querySelector('section.away')!;
    expect(card.textContent).toContain("« Accueil du soir » n'a pas abouti");
    expect(card.textContent).toContain('Et 2 autres choses moins importantes.');
    card.querySelector('button')!.click();
    http.expectOne({ method: 'DELETE', url: '/api/me/absence' }).flush(null);
    await tick();
    await tick();
    expect(page.querySelector('section.away')).toBeNull();
  });

  it('dit que tout va bien, et montre les pièces lieu par lieu, ce qui reste à ranger à la fin', async () => {
    const [now, old] = [new Date().toISOString(), new Date(Date.now() - 3.5 * 3_600_000).toISOString()];
    const lamp = { deviceId: 'd1', name: 'Lampe', kind: { category: 'light', icon: 'bi-lightbulb', color: 'switch' }, online: true, contractAt: null, switches: true, on: true, element: null };
    const card = { readings: [], things: [], others: 1, offline: 0, lights: 0, lit: 0 };
    await answer([place('p2', 'Agence'), place('p1', 'Maison')], {
      expected: 3, answering: 2,
      rooms: [
        { ...card, placeId: 'p2', roomId: null },
        { ...card, placeId: 'p1', roomId: null },
        { ...card, placeId: 'p1', roomId: 'r2', readings: [{ metric: 'temperature', value: 18.2, at: old }] },
        { ...card, placeId: 'p1', roomId: 'r1', readings: [{ metric: 'temperature', value: 20.4, at: now }], things: [lamp] },
      ],
    }, [{ id: 'r1', placeId: 'p1', name: 'Bureau', icon: 'office', things: 2 }, { id: 'r2', placeId: 'p1', name: 'Salon', icon: 'living', things: 1 }]);

    expect(page.textContent).toContain('Tout va bien');
    expect(page.textContent).toContain('2 sur 3 appareils répondent. Aucune alerte.');
    expect(texts('.kb-room-head strong')).toEqual(['Bureau', 'Salon', 'Sans affectation', 'Agence']);
    // Plusieurs lieux : chaque pièce dit le sien.
    expect(texts('.kb-room-readings').slice(0, 3)).toEqual(['Maison Température 20,4 °C', 'Maison Température 18,2 °C il y a 3 h', 'Maison']);
    const lit = page.querySelector<HTMLInputElement>('.kb-room-thing input')!;
    expect([lit.checked, lit.getAttribute('aria-label')]).toEqual([true, 'Lampe : marche ou arrêt']);
    expect(page.querySelector('.kb-arrange')).toBeNull();
  });

  it("ne dit pas que tout va bien quand une panne vient de commencer", async () => {
    await answer([place('p1', 'Maison')], { expected: 1, answering: 0, faults: { count: 1, first: [] } });
    expect(texts('#watch-title')).toEqual(["Rien d'urgent"]);
    expect(texts('.kb-state-card a')).toEqual(['1 panne en cours']);
  });

  it('montre d\'avance ce que l\'on allume, et revient en arrière si rien ne part', async () => {
    const lamp = { deviceId: 'd1', name: 'Lampe', kind: { category: 'light', icon: 'bi-lightbulb', color: 'switch' }, online: true, contractAt: null, switches: true, on: false, element: null };
    await answer([place('p1', 'Maison')], { expected: 1, answering: 1, rooms: [{ placeId: 'p1', roomId: null, readings: [], things: [lamp], others: 0, offline: 0, lights: 1, lit: 0 }] });
    const text = () => texts('.kb-room-thing .text-secondary')[0];
    const input = page.querySelector<HTMLInputElement>('.kb-room-thing input')!;
    input.click();
    await tick();
    expect(text()).toContain('En marche');
    expect(text()).toContain('à confirmer');
    const post = http.expectOne('/api/devices/d1/commands');
    expect(post.request.body).toEqual({ type: 'switch', data: { state: 'on' } });
    post.flush(null, { status: 409, statusText: 'Conflict' });
    await tick();
    expect(text()).toBe("À l'arrêt");
    expect(input.checked).toBe(false);
  });

  it('dit ce qu\'une porte a annoncé, et éteint les lumières d\'une pièce d\'un seul geste', async () => {
    const kind = { category: 'contact', icon: 'bi-door-open', color: 'humidity' };
    const door = { deviceId: 'd2', name: 'Porte', kind, online: true, contractAt: null, switches: false, on: null, element: null, last: { signal: 'temperature', at: new Date(Date.now() - 3.5 * 3_600_000).toISOString() } };
    await answer([place('p1', 'Maison')], { expected: 1, answering: 1, rooms: [{ placeId: 'p1', roomId: null, readings: [], things: [door, { ...door, deviceId: 'd3', last: null }], others: 2, offline: 0, lights: 2, lit: 1 }] });
    expect(texts('.kb-room-thing .text-secondary')).toEqual(['Température · il y a 3 h', 'En ligne']);
    expect(page.querySelector('.kb-room-thing input')).toBeNull();
    page.querySelector<HTMLButtonElement>('.kb-room-off')!.click();
    const post = http.expectOne('/api/dashboard/lights-out');
    expect(post.request.body).toEqual({ placeId: 'p1', roomId: null });
    post.flush({ sent: [], missed: ['Lampadaire'] });
    await tick();
    expect(TestBed.inject(Toasts).items().map((one) => one.text)).toEqual(['Maison : sans succès pour Lampadaire']);
  });

  it('montre cinq choses à regarder, puis toutes, et laisse dire qu\'une absence est voulue', async () => {
    const offline = Array.from({ length: 6 }, (_, i) => ({ id: `d${i}`, name: `Capteur ${i}`, placeId: 'p1', roomId: null, lastSeenAt: '2026-12-01T08:00:00Z' }));
    await answer([place('p1', 'Maison', 7)], { expected: 7, answering: 1, watch: { ...nothing, offline, batteries: [{ deviceId: 'd9', name: 'Porte', placeId: 'p1', percent: 7 }] } });
    expect(texts('#watch-title')).toEqual(['7 choses à regarder']);
    expect(texts('.kb-state-card li strong').length).toBe(5);
    page.querySelector<HTMLButtonElement>('.kb-state-card > .btn-link')!.click();
    await tick();
    expect(texts('.kb-state-card li strong').at(-1)).toBe('Batterie faible : Porte');
    // Seulement pour un appareil muet.
    expect(texts('.kb-state-card li button').length).toBe(6);
    page.querySelector<HTMLButtonElement>('.kb-state-card li button')!.click();
    http.expectOne({ method: 'POST', url: '/api/devices/d0/expected-offline' }).flush(null);
    await tick();
    http.expectOne('/api/dashboard');
  });

  it("dit quand une batterie sera vide, si Kiwibi le sait", async () => {
    const battery = (name: string, hours: number | null) => ({ deviceId: name, name, placeId: 'p1', percent: 12, hours });
    await answer([place('p1', 'Maison')], { expected: 3, answering: 3, watch: { ...nothing, batteries: [battery('Porte', null), battery('Montre', 1.8), battery('Radio', 0)] } });
    expect(texts('.kb-state-card li strong')).toEqual(['Batterie faible : Porte', 'Montre : batterie vide dans environ 2 heures', 'Radio : batterie presque vide']);
  });

  it("montre l'accueil composé, et garde ce que l'on change dans « Personnaliser »", async () => {
    const light = { id: 'd1', deviceId: 'd1', deviceName: 'Lampe', placeId: 'p1', online: true, contractAt: null, state: { switch: 'on' }, type: 'switch', elementId: null, element: null, kind: { category: 'light', icon: 'bi-lightbulb', color: 'switch' } };
    const scene = (id: string, name: string) => ({ id, placeId: 'p1', name, icon: 'film', steps: [], backUntil: null });
    const layout = { widgets: [{ kind: 'scene', size: 2, id: 's2' }, { kind: 'scene', size: 1, id: 'partie' }], follows: ['favorites'] };
    await answer([place('p1', 'Maison')], { expected: 1, answering: 1, layout }, [], [light], [scene('s1', 'Film'), scene('s2', 'Nuit')]);
    const names = () => [...page.querySelectorAll('.kb-board > li')].map((li) => li.getAttribute('aria-label'));
    // L'ambiance retirée n'y est pas, le favori suivi arrive à la fin.
    expect(names()).toEqual(['Nuit', 'Lampe : Marche ou arrêt']);
    expect(texts('.kb-board-legend li')).toEqual(['Maison et ambiances', 'Appareils']);

    const button = (text: string) => [...page.querySelectorAll('button')].find((b) => b.textContent!.includes(text))!;
    button('Personnaliser').click();
    await tick();
    for (const request of http.match((r) => r.url === '/api/map/devices' || r.url === '/api/map/things')) request.flush([]);
    await tick();
    page.querySelectorAll('.kb-board.editing .kb-grip')[1].dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowLeft' }));
    await tick();
    expect(names()).toEqual(['Lampe : Marche ou arrêt', 'Nuit']);
    button('Terminé').click();
    const put = http.expectOne({ method: 'PUT', url: '/api/me/home' });
    expect(put.request.body).toEqual({ widgets: [{ kind: 'favorite', size: 1, id: 'd1' }, { kind: 'scene', size: 2, id: 's2' }], follows: ['favorites'] });
    put.flush(null);
    await tick();
    expect(names()).toEqual(['Lampe : Marche ou arrêt', 'Nuit']);

    button('Personnaliser').click();
    await tick();
    button("Revenir à l'accueil d'origine").click();
    await tick();
    expect(names()).toEqual(['Film', 'Nuit', 'Lampe : Marche ou arrêt', "Aujourd'hui"]);
    button('Terminé').click();
    http.expectOne({ method: 'DELETE', url: '/api/me/home' }).flush(null);
  });

  it('propose de ranger, une fois', async () => {
    await answer([place('p1', 'Maison')], { expected: 1, answering: 1 });
    expect(page.querySelector('.kb-arrange')).not.toBeNull();
    page.querySelector<HTMLButtonElement>('.kb-arrange button')!.click();
    await tick();
    expect(page.querySelector('.kb-arrange')).toBeNull();
    expect(localStorage.getItem('kiwibi.arrange-later')).toBe('1');
  });

  it('guide celui qui commence, étape par étape', async () => {
    await answer([], { firstSteps: { place: false, waiting: null } });
    const steps = () => [...page.querySelectorAll('.kb-first-steps-list > li')].map((li) => li.className);
    expect(page.textContent).toContain('Premiers pas');
    expect(steps()).toEqual(['current', 'later', 'later']);
    expect(page.querySelector('.kb-first-steps button')?.textContent).toContain('Créer un lieu');
    expect(page.querySelector('.kb-state-card')).toBeNull();
  });

  it('ne dit pas que tout va bien quand un appareil attend encore sa carte', async () => {
    await answer([place('p1', 'Maison', 1)], { firstSteps: { place: true, waiting: { id: 'd1', name: 'Lampe' } } });
    const steps = [...page.querySelectorAll('.kb-first-steps-list > li')].map((li) => li.className);
    expect(steps).toEqual(['done', 'done', 'current']);
    expect(page.textContent).toContain('« Lampe » attend sa carte');
    expect(page.textContent).not.toContain('Tout va bien');
  });

  it("dit ce qui est inhabituel, sans en faire un problème, et l'accepte pour une semaine", async () => {
    const unusual = [{
      id: 'u1', deviceId: 'cave', deviceName: 'Cave', placeId: 'p', roomId: null, metric: 'temperature', side: 'above', value: 24.5, low: 17, high: 19,
      notice: 21, since: '2026-12-31T08:00:00Z',
    }];
    await answer([place('p', 'Maison', 1)], { expected: 1, answering: 1, unusual });
    const card = page.querySelector('.kb-state-card.unusual')!;
    expect(card.textContent).toContain("Cave : plus chaud que d'habitude");
    expect(card.textContent).toMatch(/24,5\s°C, d'habitude de 17 à 19\s°C à cette heure/);
    expect(page.textContent).toContain('Tout va bien');
    (card.querySelector('button[aria-label$="C\'est normal"]') as HTMLButtonElement).click();
    http.expectOne({ method: 'POST', url: '/api/unusual/u1/normal' }).flush(null);
    await tick();
    expect(http.match('/api/dashboard')).toHaveLength(1);
  });
});
