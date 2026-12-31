import { Point, segments, timeTicks, usualBand, valueTicks } from './chart';

const at = (minute: number): Point => ({
  at: new Date(Date.UTC(2026, 11, 17, 10, minute)).toISOString(), average: 1, min: 1, max: 1,
});

describe('graphique', () => {
  it('choisit des graduations rondes qui entourent les valeurs', () => {
    expect(valueTicks(20.3, 21.8, 4)).toEqual([20, 20.5, 21, 21.5, 22]);
    expect(valueTicks(-3, 12, 4)).toEqual([-5, 0, 5, 10, 15]);
    expect(valueTicks(0.1, 0.3, 2)).toEqual([0.1, 0.2, 0.3]);
  });

  it('laisse de la place autour d’une valeur qui ne bouge pas', () => {
    const ticks = valueTicks(21, 21, 4);
    expect(ticks[0]).toBeLessThan(21);
    expect(ticks.at(-1)).toBeGreaterThan(21);
  });

  it('gradue le temps en heures rondes, puis en jours, même quand on change d’heure', () => {
    const start = new Date(2026, 11, 17, 8, 7).getTime();
    const hour = timeTicks(start, start + 3_600_000, 6).map((t) => new Date(t).getMinutes());
    expect(hour).toEqual([10, 20, 30, 40, 50, 0]);
    const march = new Date(2026, 2, 26, 9).getTime();
    const days = timeTicks(march, march + 7 * 86_400_000, 7).map((t) => new Date(t).getHours());
    expect(days).toEqual([0, 0, 0, 0, 0, 0, 0]);
    for (const count of [3, 5, 8]) expect(timeTicks(march, march + 30 * 86_400_000, count).length).toBeLessThanOrEqual(count + 1);
  });

  it('coupe la courbe quand des mesures manquent', () => {
    expect(segments([])).toEqual([]);
    expect(segments([at(0)]).map((s) => s.length)).toEqual([1]);
    expect(segments([at(0), at(1), at(2), at(3), at(30), at(31)]).map((s) => s.length)).toEqual([4, 2]);
    // Une carte lente n'est pas une carte en panne.
    expect(segments([at(0), at(15), at(30), at(45)])).toHaveLength(1);
  });

  it('relie la zone habituelle d\'heure en heure, jusqu\'aux deux bords', () => {
    const noon = Date.UTC(2026, 11, 30, 12);
    const all = Array.from({ length: 24 }, (_, hour) => ({ hour, low: hour, high: hour + 2 }));
    const [part, ...others] = usualBand(all, noon, noon + 2 * 3_600_000);
    expect(others).toEqual([]);
    // Le milieu de l'heure porte sa valeur ; les bords sont entre deux.
    expect(part.map((p) => [(p.time - noon) / 60_000, p.low, p.high])).toEqual([[0, 11.5, 13.5], [30, 12, 14], [90, 13, 15], [120, 13.5, 15.5]]);
    // Une fenêtre plus courte que l'heure, et la nuit qui passe de 23 à 0.
    expect(usualBand(all, noon, noon + 600_000)[0]).toHaveLength(2);
    expect(usualBand(all, noon + 11 * 3_600_000, noon + 13 * 3_600_000)).toHaveLength(1);
  });

  it('coupe la zone là où une heure n\'est pas connue', () => {
    const noon = Date.UTC(2026, 11, 30, 12);
    const some = [10, 11, 12, 15, 16, 17].map((hour) => ({ hour, low: 1, high: 2 }));
    expect(usualBand(some, noon, noon + 5 * 3_600_000)).toHaveLength(2);
    expect(usualBand([], noon, noon + 3_600_000)).toEqual([]);
  });
});
