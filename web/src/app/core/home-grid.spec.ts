import { Cell, arrange } from './home-grid';

const cell = (item: string, columns = 1, rows = 1, elastic = false): Cell<string> => ({ item, columns, rows, elastic });
const places = (cells: Cell<string>[], columns: number) =>
  Object.fromEntries(arrange(cells, columns).map((b) => [b.item, [b.row, b.column, b.width, b.height]]));

describe("grille de l'accueil", () => {
  it('place dans l\'ordre, et remplit les vides en étirant un voisin', () => {
    expect(places([cell('a'), cell('b'), cell('c', 2), cell('d', 4)], 4)).toEqual({ a: [0, 0, 1, 1], b: [0, 1, 1, 1], c: [0, 2, 2, 1], d: [1, 0, 4, 1] });
    // Une photo haute : les deux petits à côté se partagent ce qui reste.
    expect(places([cell('photo', 2, 2, true), cell('a'), cell('b')], 4)).toEqual({ photo: [0, 0, 2, 2], a: [0, 2, 1, 2], b: [0, 3, 1, 2] });
    // Plus large que l'écran : toute la largeur.
    expect(places([cell('a', 4)], 2)).toEqual({ a: [0, 0, 2, 1] });
    expect(arrange([], 4)).toEqual([]);
  });

  it('étire d\'abord ce qui y gagne', () => {
    expect(places([cell('a', 2), cell('carte', 1, 1, true)], 4)).toEqual({ a: [0, 0, 2, 1], carte: [0, 2, 2, 1] });
  });

  it('ne laisse jamais de vide, et ne superpose rien', () => {
    let seed = 7;
    const random = (max: number) => (seed = (seed * 16807) % 2147483647) % max;
    for (let turn = 0; turn < 1500; turn++) {
      const columns = turn % 2 ? 4 : 2;
      const cells = Array.from({ length: 1 + random(16) }, (_, i) => cell(`${i}`, [1, 1, 2, 4][random(4)], 1 + random(3), random(2) === 0));
      const boxes = arrange(cells, columns);
      const taken = new Set<string>();
      for (const b of boxes) for (let r = b.row; r < b.row + b.height; r++) for (let c = b.column; c < b.column + b.width; c++) {
        expect(taken.has(`${r}/${c}`)).toBe(false);
        taken.add(`${r}/${c}`);
      }
      expect(boxes.length).toBe(cells.length);
      expect(taken.size).toBe(columns * Math.max(...boxes.map((b) => b.row + b.height)));
    }
  });
});
