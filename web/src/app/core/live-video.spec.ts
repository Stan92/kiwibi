import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ANSWER_WITHIN, ASK_AFTER, LivePlayer, PING } from './live-video';
import { provideTestTranslation } from './translation';

class FakeLink {
  static last: FakeLink;
  connectionState = 'new';
  iceGatheringState = 'complete';
  localDescription: { sdp: string } | null = null;
  closed = false;
  ontrack: ((event: { track: object }) => void) | null = null;
  onconnectionstatechange: (() => void) | null = null;
  constructor() { FakeLink.last = this; }
  addTransceiver() {}
  createOffer = async () => ({ sdp: 'v=0 demande' });
  setLocalDescription = async (given: { sdp: string }) => void (this.localDescription = given);
  setRemoteDescription = async () => {};
  close() { this.closed = true; }
  becomes(state: string) {
    this.connectionState = state;
    this.onconnectionstatechange?.();
  }
}

describe('Le lecteur du direct', () => {
  let player: LivePlayer;
  let http: HttpTestingController;
  const settle = () => vi.advanceTimersByTimeAsync(0);
  const session = (minutes = 30) => ({ id: 'moi', answer: 'v=0 réponse', until: new Date(Date.now() + minutes * 60_000).toISOString(), watching: ['Julie'] });

  beforeEach(() => {
    vi.useFakeTimers();
    vi.stubGlobal('RTCPeerConnection', FakeLink);
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideTestTranslation(), LivePlayer] });
    player = TestBed.inject(LivePlayer);
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
  });

  async function watch(minutes = 30): Promise<void> {
    void player.start('entree', false);
    await settle();
    http.expectOne('/api/devices/entree/live').flush(session(minutes));
    await settle();
    FakeLink.last.becomes('connected');
  }
  /** Le temps passe, et le serveur répond à chaque signe de vie. */
  async function pass(ms: number): Promise<void> {
    for (let gone = 0; gone < ms; gone += PING) {
      await vi.advanceTimersByTimeAsync(Math.min(PING, ms - gone));
      http.match((r) => r.method === 'POST' && r.url === '/api/live/moi').forEach((r) => r.flush(session()));
      await settle();
    }
  }

  it("demande si quelqu'un regarde toujours, et s'arrête sans réponse", async () => {
    await watch();
    expect(player.phase()).toBe('live');
    await pass(ASK_AFTER);
    expect(player.phase()).toBe('still');
    player.stay();
    expect(player.phase()).toBe('live');
    await pass(ASK_AFTER);
    expect(player.phase()).toBe('still');
    await pass(ANSWER_WITHIN);
    expect(player.phase()).toBe('ready');
    expect(FakeLink.last.closed).toBe(true);
    http.expectOne({ method: 'DELETE', url: '/api/live/moi' });
  });

  it("abandonner pendant l'attente retire la demande", async () => {
    void player.start('entree', true);
    await settle();
    const asked = http.expectOne('/api/devices/entree/live');
    expect(asked.request.body).toEqual({ offer: 'v=0 demande', full: true });
    player.stop();
    expect(asked.cancelled).toBe(true);
    expect(player.phase()).toBe('ready');
  });

  it('dit ce que le serveur répond quand la vidéo ne vient pas', async () => {
    void player.start('entree', false);
    await settle();
    http.expectOne('/api/devices/entree/live').flush({ detail: 'Cette caméra est hors ligne.' }, { status: 409, statusText: 'Conflict' });
    await settle();
    expect([player.phase(), player.problem()]).toEqual(['failed', 'Cette caméra est hors ligne.']);
  });

  it('distingue la fin de la séance, un direct éteint et une coupure passagère', async () => {
    await watch(0);
    await vi.advanceTimersByTimeAsync(PING);
    http.expectOne('/api/live/moi').flush(null, { status: 404, statusText: 'Not Found' });
    await settle();
    expect(player.problem()).toContain('séance est terminée');

    await watch();
    await vi.advanceTimersByTimeAsync(PING);
    http.expectOne((r) => r.method === 'POST' && r.url === '/api/live/moi').error(new ProgressEvent('error'));
    await settle();
    expect(player.phase()).toBe('live');
    await vi.advanceTimersByTimeAsync(PING);
    http.expectOne((r) => r.method === 'POST' && r.url === '/api/live/moi').flush(null, { status: 404, statusText: 'Not Found' });
    await settle();
    expect([player.phase(), player.problem()]).toEqual(['ready', 'Le direct a été arrêté.']);
  });

  it("sur un écran mural, suit le temps donné par le serveur et se prolonge d'un geste", async () => {
    void player.startWall(3);
    await settle();
    http.expectOne('/api/wall/widgets/3/live').flush({ id: 'mur', answer: 'v=0 réponse', left: 120, more: true });
    await settle();
    FakeLink.last.becomes('connected');
    expect(player.phase()).toBe('live');
    expect(player.ends()! - Date.now()).toBe(120_000);
    await vi.advanceTimersByTimeAsync(PING);
    const ping = http.expectOne('/api/wall/live/mur');
    expect(ping.request.body).toEqual({ more: false });
    ping.flush({ id: 'mur', answer: null, left: 110, more: true });
    await settle();
    void player.extend();
    const more = http.expectOne('/api/wall/live/mur');
    expect(more.request.body).toEqual({ more: true });
    more.flush({ id: 'mur', answer: null, left: 60, more: false });
    await settle();
    expect([player.ends()! - Date.now(), player.more(), player.phase()]).toEqual([60_000, false, 'live']);
    player.stop();
    http.expectOne({ method: 'DELETE', url: '/api/wall/live/mur' });
    expect(player.ends()).toBeNull();
  });

  it("s'arrête quand la page n'est plus visible", async () => {
    await watch();
    vi.spyOn(document, 'hidden', 'get').mockReturnValue(true);
    document.dispatchEvent(new Event('visibilitychange'));
    expect(player.phase()).toBe('ready');
    vi.restoreAllMocks();
  });
});
