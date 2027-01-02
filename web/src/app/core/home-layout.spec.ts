import { HomeWidget, Offers, capped, keyOfWidget, maxWidgets, naturesIn, resolve } from './home-layout';

const scene = (id: string): HomeWidget => ({ kind: 'scene', size: 1, id });
const favorite = (id: string): HomeWidget => ({ kind: 'favorite', size: 1, id });
const today: HomeWidget = { kind: 'today', size: 4 };
const offers: Offers = { modes: [{ kind: 'mode', size: 4, placeId: 'p' }], scenes: [scene('film'), scene('nuit')], favorites: [favorite('lampe')], rooms: [{ kind: 'room', size: 1, id: 'salon', placeId: 'p' }] };
const keys = (widgets: HomeWidget[]) => widgets.map((w) => w.id ?? w.kind);

describe('accueil composé', () => {
  it("montre tout à l'origine, aujourd'hui à la fin", () => {
    expect(keys(resolve(null, offers, () => true))).toEqual(['mode', 'film', 'nuit', 'lampe', 'salon', 'today']);
  });

  it('garde l\'ordre et la taille choisis, oublie ce qui n\'existe plus, et ajoute à la fin ce qui est suivi', () => {
    const widgets: HomeWidget[] = [today, { ...scene('nuit'), size: 2 }, scene('partie')];
    const exists = (w: HomeWidget) => w.id !== 'partie';
    const shown = resolve({ widgets, follows: ['scenes'] }, offers, exists);
    expect(keys(shown)).toEqual(['today', 'nuit', 'film']);
    expect(shown[1].size).toBe(2);
    expect(keys(resolve({ widgets, follows: [] }, offers, exists))).toEqual(['today', 'nuit']);
  });

  it("s'arrête au nombre permis, sans perdre aujourd'hui", () => {
    const many = Array.from({ length: 60 }, (_, i) => scene(`${i}`));
    expect(capped([...many, today]).length).toBe(maxWidgets);
    expect(capped([...many, today]).at(-1)).toEqual(today);
    expect(capped([today, ...many])[0]).toEqual(today);
    expect(capped(many.slice(0, 3)).length).toBe(3);
  });

  it('n\'explique que les couleurs présentes, toujours dans le même ordre', () => {
    expect(naturesIn([today, favorite('a'), scene('b')]).map((n) => n.code)).toEqual(['house', 'thing', 'info']);
    expect(keyOfWidget({ ...scene('a'), size: 2 })).toBe(keyOfWidget({ ...scene('a'), placeId: null }));
  });
});
