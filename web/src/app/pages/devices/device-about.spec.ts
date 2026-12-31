import { provideHttpClient } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Catalog, Contract, Vocabulary } from '../../core/catalog';
import { Device } from '../../core/models';
import { DeviceAbout } from './device-about';
import { provideTestTranslation } from '../../core/translation';

const contract = {
  at: '2026-12-21T10:00:00Z', model: 'lamp', name: 'Lampe', maker: null, signals: [], orders: [],
  about: { glow: 'Lumière, en lumens.', 'blink:': 'Trois éclats brefs.' }, aboutOrigin: { glow: 'Lumière, en lumens.', 'blink:': 'Trois éclats brefs.' }, aboutPrint: 'P1', confidential: ['knocked'],
  describable: ['glow', 'blink:'],
} as unknown as Contract;
const lamp: Device = {
  id: 'lamp', name: 'Lampe', category: null, kind: { category: 'other', icon: 'bi-cpu', color: 'other' }, linked: true, placeId: 'p1', position: null, online: true, lastSeenAt: null, version: null, sdk: null,
  capabilities: [], state: {}, latest: [], contractAt: contract.at, forAssistant: true, aboutAccepted: null, closed: ['knocked'],
  abouts: {}, roomId: null, elementRooms: [], replacing: false, row: null, elements: [],
};

describe('description d’un appareil', () => {
  let fixture: ComponentFixture<DeviceAbout>;
  let page: HTMLElement;

  beforeEach(async () => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideTestTranslation(), { provide: Catalog, useValue: { contractOf: () => contract, of: () => new Vocabulary([], []) } }],
    });
    fixture = TestBed.createComponent(DeviceAbout);
    fixture.componentRef.setInput('device', lamp);
    await settle();
    page = fixture.nativeElement;
  });

  const settle = async () => {
    fixture.detectChanges();
    await new Promise((resolve) => setTimeout(resolve));
    fixture.detectChanges();
  };
  const text = () => page.querySelector<HTMLInputElement>('#about-0')!;
  const accept = () => page.querySelector<HTMLInputElement>('#about-accept')!;

  it('garde ce qui est en train d’être écrit quand l’appareil est relu sans changement', async () => {
    text().value = 'Ma description';
    text().dispatchEvent(new Event('input'));
    accept().click();
    await settle();

    // Une mesure arrive : l'appareil est relu, avec les mêmes descriptions.
    fixture.componentRef.setInput('device', { ...lamp, latest: [{ metric: 'glow', value: 3, at: '2026-12-21T10:01:00Z' }] });
    await settle();
    expect(text().value).toBe('Ma description');
    expect(accept().checked).toBe(true);

    // Enregistré ailleurs : le formulaire repart de ce qui est gardé.
    fixture.componentRef.setInput('device', { ...lamp, abouts: { glow: { text: 'Écrit ailleurs', card: 'Lumière, en lumens.' } } });
    await settle();
    expect(text().value).toBe('Écrit ailleurs');
  });
});
