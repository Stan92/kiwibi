import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Catalog, Contract, Vocabulary, aboutName, closedName } from './catalog';
import { Profile } from './models';
import { Session } from './session';

const answer = (lampName = 'Intensité') => ({
  signals: [{ code: 'temperature', kind: 'measure', name: 'Température', unit: '°C', decimals: 1, alert: false }],
  orders: [{ code: 'reboot', name: 'Redémarrer', parameters: [], warning: null }],
  categories: [],
  contracts: {
    lamp: {
      at: '2026-12-18T10:00:00Z', model: 'desk_lamp', name: 'Lampe de bureau', maker: 'Atelier',
      signals: [{ code: 'glow', kind: 'measure', name: 'Éclat', unit: 'lm', decimals: 0, alert: false }],
      orders: [{ code: 'glow_level', name: lampName, parameters: [], warning: null }],
      about: {}, aboutPrint: null, aboutOrigin: {}, confidential: [], describable: [],
    },
  },
});

describe('Catalog et contrats', () => {
  let http: HttpTestingController;
  let catalog: Catalog;

  const settle = async () => {
    TestBed.tick();
    await new Promise((resolve) => setTimeout(resolve));
    TestBed.tick();
  };

  beforeEach(async () => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(), provideHttpClientTesting(),
        { provide: Session, useValue: { profile: signal({} as Profile) } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    catalog = TestBed.inject(Catalog);
    catalog.words();
    await settle();
    http.expectOne((r) => r.url === '/api/catalog').flush(answer());
    await settle();
  });

  it('donne à une carte qui s’est décrite son propre vocabulaire', () => {
    expect(catalog.of('lamp').order('glow_level')?.name).toBe('Intensité');
    expect(catalog.of('lamp').measure({ metric: 'glow', value: 420 })).toBe('420 lm');
    // Le vocabulaire commun reste disponible pour elle.
    expect(catalog.of('lamp').name('temperature')).toBe('Température');
    expect(catalog.contractOf('lamp')?.name).toBe('Lampe de bureau');
  });

  it('ne prête pas ce vocabulaire aux autres appareils', () => {
    expect(catalog.of('other').order('glow_level')).toBeUndefined();
    expect(catalog.of(null).name('glow')).toBe('glow');
    expect(catalog.words().order('glow_level')).toBeUndefined();
    expect(catalog.contractOf('other')).toBeNull();
  });

  it('nomme une mesure décrite quand l’appareil n’est pas connu', () => {
    expect(catalog.all().name('glow')).toBe('Éclat');
    expect(catalog.all().name('temperature')).toBe('Température');
  });

  it('se relit quand un appareil affiché a changé de contrat', async () => {
    catalog.follow([{ id: 'lamp', contractAt: '2026-12-18T10:00:00Z' }, { id: 'other', contractAt: null }]);
    await settle();
    http.expectNone((r) => r.url === '/api/catalog');

    catalog.follow([{ id: 'lamp', contractAt: '2026-12-18T11:00:00Z' }]);
    await settle();
    http.expectOne((r) => r.url === '/api/catalog').flush(answer('Puissance'));
    await settle();
    expect(catalog.of('lamp').order('glow_level')?.name).toBe('Puissance');
  });
});

describe('Descriptions et données confidentielles', () => {
  const words = new Vocabulary(
    [{ code: 'presence', kind: 'measure', name: 'Présence', unit: null, decimals: 0, alert: false }],
    [
      { code: 'tone', name: 'Tonalité', warning: null, parameters: [{ code: 'value', name: 'Valeur', kind: 'number', required: true, min: 1, max: 9, choices: [], unit: null }] },
      { code: 'alarm', name: 'Réveil', warning: null, parameters: [
        { code: 'time', name: 'Heure', kind: 'time', required: true, min: null, max: null, choices: [], unit: null },
        { code: 'text', name: 'Message', kind: 'text', required: false, min: null, max: 40, choices: [], unit: null },
      ] },
    ],
  );

  it('nomme ce qui est gardé pour soi', () => {
    expect(closedName('presence.bed', words)).toBe('Présence (bed)');
    expect(closedName('tone:value', words)).toBe('Tonalité');
    expect(closedName('alarm:text', words)).toBe('Réveil, Message');
    expect(closedName('gone:x', words)).toBe('gone');
  });

  it('met un nom en face de chaque description', () => {
    expect(['presence', 'tone:', 'gone:'].map((key) => aboutName(key, words))).toEqual(['Présence', 'Tonalité', 'gone:']);
  });
});
