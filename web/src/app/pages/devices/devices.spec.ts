import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Live } from '../../core/live';
import { DeviceList, Profile } from '../../core/models';
import { Session } from '../../core/session';
import { Devices } from './devices';
import { provideTestTranslation } from '../../core/translation';

const list = (names: string[], total = names.length, number = 1): DeviceList => ({
  page: {
    items: names.map((name) => ({
      id: name, name, category: null, kind: { category: 'other', icon: 'bi-cpu', color: 'other' }, linked: true, placeId: 'p1', position: null, online: true, lastSeenAt: null, version: null, sdk: null,
      capabilities: [], state: {}, latest: [], contractAt: null, forAssistant: true, aboutAccepted: null, closed: [], elements: [], abouts: {}, roomId: null, elementRooms: [], replacing: false, row: null,
    })),
    total, number, size: 10,
  },
  online: total, offline: 0, causes: {},
});

describe('Devices', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<Devices>;
  let page: HTMLElement;
  const changes = signal(0);
  const canManage = signal(true);

  beforeEach(() => {
    changes.set(0);
    canManage.set(true);
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]), provideHttpClient(), provideHttpClientTesting(), provideTestTranslation(),
        { provide: Live, useValue: { changes } },
        {
          provide: Session,
          useValue: { canManage, isSuper: canManage, member: () => true, signedIn: () => true, profile: signal({} as Profile) },
        },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(Devices);
    page = fixture.nativeElement;
  });

  const tick = async () => {
    fixture.detectChanges();
    await new Promise((resolve) => setTimeout(resolve));
    fixture.detectChanges();
  };
  /** Répond à la demande d'appareils en cours, et rend ses paramètres. */
  const answer = async (body: DeviceList) => {
    await tick();
    const request = http.expectOne((r) => r.url === '/api/devices');
    request.flush(body);
    http.match('/api/places').forEach((r) =>
      r.flush([{ id: 'p1', name: 'Maison', position: null, devices: 12, offline: 0 }]));
    await tick();
    return request.request.params.toString();
  };
  const names = () => [...page.querySelectorAll('tbody .kb-name')].map((e) => e.textContent);
  const button = (text: string) =>
    [...page.querySelectorAll('button')].find((b) => b.textContent!.trim().startsWith(text))!;

  it('demande les pages au serveur, et revient à la première quand un filtre change', async () => {
    expect(await answer(list(['Salon'], 12))).toBe('page=1');
    page.querySelector<HTMLElement>('[aria-label="Page 2"]')!.click();
    expect(await answer(list(['Entrée'], 12, 2))).toBe('page=2');
    expect(names()).toEqual(['Entrée']);
    button('Hors ligne').click();
    expect(await answer(list([]))).toBe('page=1&online=false');
    expect(page.textContent).toContain('Aucun appareil ne correspond à ces filtres.');
  });

  it('relit la page à chaque annonce, et garde la liste pendant une panne', async () => {
    await answer(list(['Salon']));
    changes.set(1);
    await answer(list(['Salon', 'Entrée']));
    expect(names()).toEqual(['Salon', 'Entrée']);
    changes.set(2);
    await tick();
    http.expectOne((r) => r.url === '/api/devices').flush(null, { status: 503, statusText: 'Unavailable' });
    await tick();
    expect(names()).toEqual(['Salon', 'Entrée']);
    expect(page.querySelector('[role=alert]')!.textContent).toContain("n'a pas pu être lue");
  });

  it('ne propose aucune action à un simple utilisateur', async () => {
    await answer(list(['Salon']));
    expect(page.querySelector('[aria-label="Autres actions pour Salon"]')).not.toBeNull();
    canManage.set(false);
    await tick();
    expect(page.querySelector('[aria-label="Autres actions pour Salon"]')).toBeNull();
    expect(button('Ajouter')).toBeUndefined();
  });
});
