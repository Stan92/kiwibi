import { TestBed } from '@angular/core/testing';
import { BatteryOutlook, leftText, outlookText } from './battery';
import { provideTestTranslation } from './translation';

describe('la fin d\'une batterie', () => {
  beforeEach(() => TestBed.configureTestingModule({ providers: [provideTestTranslation()] }));

  it('reste une estimation', () => {
    expect([0.2, 0.74, 0.75, 1.49, 1.5, 5.4, 35.9, 36, 150, 24 * 90].map(leftText)).toEqual([
      "moins d'une heure", "moins d'une heure", 'environ 1 heure', 'environ 1 heure', 'environ 2 heures', 'environ 5 heures',
      'environ 36 heures', 'environ 2 jours', 'environ 6 jours', 'plus de 2 mois',
    ]);
  });

  it('se tait quand Kiwibi ne sait pas', () => {
    const said = (battery: Partial<BatteryOutlook>) => outlookText({ outlook: 'draining', hours: null, learnedAt: '2026-12-24T01:30:00Z', ahead: [], ...battery }, () => '24 déc.').title;
    expect(said({ outlook: 'learning' })).toBe('Pas encore de prévision');
    expect(said({ outlook: 'steady' })).toBe('Pas de prévision en ce moment');
    expect(said({ hours: 5 })).toBe('Vide dans environ 5 heures');
    expect(said({ hours: 0 })).toBe('Batterie presque vide');
  });
});
