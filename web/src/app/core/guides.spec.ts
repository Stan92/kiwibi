import { guideCards, guides, readProgress, saveProgress } from './guides';

describe('guides', () => {
  it('a un guide derrière chaque carte sans page du wiki', () => {
    expect(guideCards.filter((card) => !card.page).map((card) => card.code)).toEqual(guides.map((guide) => guide.code));
  });

  it("n'a pas deux fois la même étape dans un chemin, et chaque étape dit quoi faire en cas d'ennui", () => {
    for (const way of guides.flatMap((guide) => guide.ways)) {
      expect(new Set(way.steps.map((step) => step.code)).size).toBe(way.steps.length);
      expect(way.steps.every((step) => step.troubles.length > 0)).toBe(true);
    }
  });

  it("reprend où l'on s'était arrêté, sauf une fois fini", () => {
    saveProgress('zigbee', 'none', 4);
    expect(readProgress('zigbee')).toEqual({ way: 'none', step: 4 });
    saveProgress('zigbee', 'none', 0);
    expect(readProgress('zigbee')).toBeNull();
  });
});
