import { batches, follow, ranked } from './machines';

const cell = (address: number, word: number, measure: string | null = null) => ({ area: 'input' as const, address, word, measure });

describe('une machine que l’on explore', () => {
  it('fait monter en tête la case qui bouge', () => {
    let cells = follow([], [cell(1, 213, 'temperature'), cell(2, 481, 'humidity'), cell(7, 0), cell(9, 12)]);
    expect(ranked(cells).map((c) => c.address)).toEqual([1, 2, 9, 7]);
    cells = follow(cells, [cell(1, 214), cell(2, 481), cell(7, 0), cell(9, 40)]);
    expect(ranked(cells).map((c) => c.address)).toEqual([9, 1, 2, 7]);
    // Revenue à sa place, elle reste en tête : on a vu qu'elle bougeait.
    cells = follow(cells, [cell(9, 12)]);
    expect(ranked(cells)[0]).toMatchObject({ address: 9, word: 12, moved: 28 });
  });

  it('compte un passage sous zéro comme un petit écart', () => {
    const cells = follow(follow([], [cell(1, 2)]), [cell(1, 65534)]);
    expect(cells[0].moved).toBe(4);
  });

  it('lit par lots de vingt', () => {
    expect(batches(Array.from({ length: 45 }, (_, i) => `input:${i}`)).map((b) => b.length)).toEqual([20, 20, 5]);
  });
});
