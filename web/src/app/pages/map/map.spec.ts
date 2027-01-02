import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { provideRouter } from '@angular/router';
import { Live } from '../../core/live';
import { Device, Position, Profile } from '../../core/models';
import { Session } from '../../core/session';
import { provideTestTranslation } from '../../core/translation';
import { DeviceMap } from '../../shared/device-map';
import { PositionPicker } from '../../shared/position-picker';
import { MapPage } from './map';

const device = (id: string, online: boolean, position: Position | null, placeId = 'p1'): Device => ({
  id, name: id, category: null, kind: { category: 'other', icon: 'bi-cpu', color: 'other' }, linked: true, placeId, position, online, lastSeenAt: null, version: null, sdk: null, capabilities: [], state: {}, latest: [], contractAt: null, forAssistant: true, aboutAccepted: null, closed: [], elements: [], abouts: {}, roomId: null, elementRooms: [], replacing: false, row: null,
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

  it('place un appareil à sa position, à défaut à celle de son lieu, et signale les autres', async () => {
    const fixture = TestBed.createComponent(MapPage);
    await tick(fixture);
    settings();
    http.expectOne('/api/places').flush([
      { id: 'p1', name: 'Maison', position: paris, devices: 2, offline: 1 },
      { id: 'p2', name: 'Bureau', position: null, devices: 1, offline: 0 },
    ]);
    http.expectOne('/api/map/devices').flush([
      device('Salon', true, null), device('Serre', false, { latitude: 43.3, longitude: 5.4 }), device('Hall', true, null, 'p2'),
    ]);
    await tick(fixture);
    const page = fixture.debugElement.query(By.directive(DeviceMap)).componentInstance as unknown as { markers(): { getLatLng(): { lat: number }; options: { title: string } }[] };
    expect(page.markers().map((m) => [m.options.title, m.getLatLng().lat])).toEqual([
      ['Salon, en ligne', 48.8583], ['Serre, hors ligne', 43.3],
    ]);
    expect(fixture.nativeElement.textContent).toContain("1 appareil n'a pas de position.");

    // Une nouvelle lecture sans changement garde les mêmes points : les groupes ouverts le restent.
    const before = page.markers();
    (fixture.componentInstance as unknown as { resource: { reload(): void } }).resource.reload();
    await tick(fixture);
    http.expectOne('/api/map/devices').flush([
      { ...device('Salon', true, null), lastSeenAt: '2026-12-17T10:00:00Z' },
      device('Serre', false, { latitude: 43.3, longitude: 5.4 }), device('Hall', true, null, 'p2'),
    ]);
    await tick(fixture);
    expect(page.markers()).toBe(before);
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
