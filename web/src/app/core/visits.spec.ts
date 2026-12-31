import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Session } from './session';
import { Visits } from './visits';

describe('visites', () => {
  const member = signal(true);
  let http: HttpTestingController;
  let shown: ReturnType<typeof vi.spyOn>;

  beforeEach(() => {
    member.set(true);
    vi.useFakeTimers({ toFake: ['Date'] });
    shown = vi.spyOn(document, 'visibilityState', 'get').mockReturnValue('visible');
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), Visits, { provide: Session, useValue: { member } }] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => {
    TestBed.resetTestingModule();
    vi.useRealTimers();
    vi.restoreAllMocks();
  });
  const touch = () => document.dispatchEvent(new Event('pointerdown'));
  const later = (minutes: number) => vi.setSystemTime(Date.now() + minutes * 60_000);

  it('note la visite à l\'ouverture, puis un geste toutes les cinq minutes au plus', async () => {
    const visits = TestBed.inject(Visits);
    http.expectOne('/api/me/visits').flush(null);
    await Promise.resolve();
    expect(visits.noted()).toBe(1);
    touch();
    http.expectNone('/api/me/visits');
    later(6);
    http.expectNone('/api/me/visits');   // sans geste, la page seule ne dit rien
    touch();
    http.expectOne('/api/me/visits');
  });

  it('attend que la page soit regardée, et réessaie après une panne', async () => {
    shown.mockReturnValue('hidden');
    const visits = TestBed.inject(Visits);
    http.expectNone('/api/me/visits');
    shown.mockReturnValue('visible');
    document.dispatchEvent(new Event('visibilitychange'));
    http.expectOne('/api/me/visits').flush(null, { status: 503, statusText: 'Arrêté' });
    await new Promise((resolve) => setTimeout(resolve));
    expect(visits.noted()).toBe(0);
    touch();
    http.expectOne('/api/me/visits');
  });

  it("ne compte pas un collaborateur en assistance", () => {
    member.set(false);
    TestBed.inject(Visits);
    touch();
    http.expectNone('/api/me/visits');
  });
});
