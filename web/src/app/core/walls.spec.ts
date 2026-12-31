import { describe, expect, it } from 'vitest';
import { defaultSize, isNight, needsDevice, needsMetric, wallAddress, weatherIcon } from './walls';

const at = (time: string) => new Date(`2026-12-25T${time}:00`);

describe('écran mural', () => {
  it('passe minuit la nuit', () => {
    expect(isNight(at('23:00'), '22:00', '07:00')).toBe(true);
    expect(isNight(at('03:00'), '22:00', '07:00')).toBe(true);
    expect(isNight(at('07:00'), '22:00', '07:00')).toBe(false);
    expect(isNight(at('12:00'), '22:00', '07:00')).toBe(false);
  });

  it('a une nuit dans la journée, ou aucune', () => {
    expect(isNight(at('13:30'), '13:00', '14:00')).toBe(true);
    expect(isNight(at('14:00'), '13:00', '14:00')).toBe(false);
    expect(isNight(at('03:00'), null, null)).toBe(false);
  });

  it("garde le code après « # »", () => {
    expect(wallAddress('abc', 'https://app.kiwibi.com')).toBe('https://app.kiwibi.com/wall#abc');
  });

  it('donne une icône à chaque temps', () => {
    expect(weatherIcon(0)).toBe('bi-sun');
    expect(weatherIcon(63)).toBe('bi-cloud-rain');
    expect(weatherIcon(73)).toBe('bi-cloud-snow');
    expect(weatherIcon(95)).toBe('bi-cloud-lightning-rain');
    expect(weatherIcon(null)).toBe('bi-cloud');
  });

  it('sait ce que demande chaque sorte de widget', () => {
    expect(needsDevice('chart')).toBe(true);
    expect(needsDevice('place')).toBe(false);
    expect(needsMetric('value')).toBe(true);
    expect(needsMetric('photo')).toBe(false);
    expect(defaultSize.place).toBe(4);
    expect(defaultSize.clock).toBe(2);
  });
});
