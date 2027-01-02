import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { WritableSignal, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { provideRouter } from '@angular/router';
import { Live } from '../../core/live';
import { MapDevice, Position, Profile } from '../../core/models';
import { Session } from '../../core/session';
import { provideTestTranslation } from '../../core/translation';
import { DeviceMap } from '../../shared/device-map';
import { PositionPicker } from '../../shared/position-picker';
import { MapPage } from './map';

const device = (id: string, online: boolean, position: Position | null, placeId = 'p1', more: Partial<MapDevice> = {}): MapDevice => ({
  id, name: id, kind: { category: 'other', icon: 'bi-cpu', color: 'other' }, placeId, roomId: null, position, online, lastSeenAt: null, value: null, objects: [], ...more,
});
const paris = { latitude: 48.8583, longitude: 2.2945 };

describe('carte', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    // jsdom ne mesure rien.
    vi.stubGlobal('ResizeObserver', class { observe() {} disconnect() {} });
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]), provideHttpClient(), provideHttpClientTesting(), provideTestTranslation(),
        { provide: Live, useValue: { changes: signal(0) } },
        {
          provide: Session,
          useValue: { canManage: () => true, isSuper: () => true, signedIn: () => true, profile: signal({} as Profile) },
        },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => vi.unstubAllGlobals());

  const tick = async (fixture: ComponentFixture<unknown>) => {
    fixture.detectChanges();
    await new Promise((resolve) => setTimeout(resolve));
    fixture.detectChanges();
  };
  const settings = () =>
    http.expectOne('/api/map').flush({ tileUrl: 'data:,{z}{x}{y}', attribution: 'OSM', canSearch: true });

  /** La page ouverte, avec trois appareils dont un sans position. */
  const open = async () => {
    const fixture = TestBed.createComponent(MapPage);
    await tick(fixture);
    settings();
    http.expectOne('/api/places').flush([
      { id: 'p1', name: 'Maison', position: paris, devices: 2, offline: 1 },
      { id: 'p2', name: 'Bureau', position: null, devices: 1, offline: 0 },
    ]);
    http.expectOne('/api/map/things').flush([
      device('Salon', true, null, 'p1', { objects: [{ id: 'a1', name: 'Lampadaire', kind: { category: 'light', icon: 'bi-lightbulb', color: 'switch' }, roomId: null }] }),
      device('Serre', false, { latitude: 43.3, longitude: 5.4 }), device('Hall', true, null, 'p2'),
    ]);
    await tick(fixture);
    await tick(fixture);
    const map = fixture.debugElement.query(By.directive(DeviceMap)).componentInstance as unknown as {
      points: Map<string, { marker: { options: { title?: string }; getLatLng(): { lat: number } } }>; show(id: string | null): void;
    };
    return { fixture, points: map.points, map };
  };

  it('place un appareil à sa position, à défaut à celle de son lieu, et signale les autres', async () => {
    const { fixture, points } = await open();
    expect([...points.values()].map(({ marker }) => [marker.options.title, marker.getLatLng().lat])).toEqual([
      ['Salon, en ligne', 48.8583], ['Serre, hors ligne', 43.3],
    ]);
    expect(fixture.nativeElement.textContent).toContain("1 appareil n'a pas de position.");
  });

  it('ne relit que ce qui a changé, sans refaire les autres points', async () => {
    try {
      const live = TestBed.inject(Live) as unknown as { changes: WritableSignal<number>; last: Map<string, Set<string>> | null };
      const { fixture, points } = await open();
      const [salon, serre] = [points.get('Salon')!.marker, points.get('Serre')!.marker];
      const change = async (last: Map<string, Set<string>> | null) => {
        vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] });
        live.last = last;
        live.changes.update((n) => n + 1);
        fixture.detectChanges();
        await vi.advanceTimersByTimeAsync(3000);
        vi.useRealTimers();
        fixture.detectChanges();
      };

      await change(new Map([['device', new Set(['Serre', 'Salon'])]]));
      // « Salon » n'est pas dans la réponse : il a été supprimé.
      http.expectOne('/api/map/things?ids=Serre,Salon').flush([device('Serre', true, { latitude: 43.3, longitude: 5.4 })]);
      await tick(fixture);
      expect([...points.keys()]).toEqual(['Serre']);
      expect(points.get('Serre')!.marker).toBe(serre);
      expect(serre.options.title).toBe('Serre, en ligne');
      expect(salon.options.title).toBe('Salon, en ligne');

      // La mesure d'un appareil dont la ligne n'est pas à l'écran, ou une alerte : rien à relire.
      await change(new Map([['measure', new Set(['Inconnu'])], ['alert', new Set(['x'])]]));
      http.expectNone((r) => r.url === '/api/map/things');
      // Après une coupure, on ne sait pas ce qui a changé.
      await change(null);
      http.expectOne('/api/map/things').flush([]);
      await tick(fixture);
      expect(points.size).toBe(0);
    } finally {
      vi.useRealTimers();
    }
  });

  it('choisit une position par une adresse, et explique une panne', async () => {
    const fixture = TestBed.createComponent(PositionPicker);
    await tick(fixture);
    settings();
    await tick(fixture);
    const element: HTMLElement = fixture.nativeElement;
    const search = async (text: string) => {
      element.querySelector('input')!.value = text;
      element.querySelector<HTMLElement>('[aria-label="Chercher"]')!.click();
      await tick(fixture);
      return http.expectOne({ method: 'POST', url: '/api/map/search' });
    };
    (await search('Tour')).flush({ detail: 'La recherche ne répond pas.' }, { status: 503, statusText: 'Unavailable' });
    await tick(fixture);
    expect(element.querySelector('[role=status]')!.textContent).toContain('La recherche ne répond pas.');

    const request = await search('Tour Eiffel');
    expect(request.request.body).toEqual({ text: 'Tour Eiffel' });
    request.flush([{ name: 'Tour Eiffel, Paris', position: { latitude: 48.858260200000004, longitude: 2.2944990543196795 } }]);
    await tick(fixture);
    element.querySelector<HTMLElement>('.list-group button')!.click();
    await tick(fixture);
    expect(fixture.componentInstance.position()).toEqual({ latitude: 48.85826, longitude: 2.294499 });
    expect(element.querySelector('.list-group')).toBeNull();
  });
});
