import { MAX_POINTS, decode, encode, extend, isFull } from './drawing';

describe('dessin', () => {
  it('s’écrit comme les cartes le lisent', () => {
    const strokes = [{ ink: 1, points: [[10, 11], [32, 64]] as [number, number][] }, { ink: 3, points: [[255, 255]] as [number, number][] }];
    expect(encode(strokes)).toBe('10a0b2040.3ffff');
    expect(decode('10a0b2040.3ffff')).toEqual(strokes);
    expect(decode('')).toEqual([]);
  });

  it('ne garde pas un point trop proche, et s’arrête quand il est plein', () => {
    const start = decode('00000');
    expect(extend(start, [2, 2])).toBe(start);
    expect(encode(extend(start, [10, 0]))).toBe('000000a00');
    const full = decode('0' + '1020'.repeat(MAX_POINTS));
    expect(isFull(full)).toBe(true);
    expect(extend(full, [200, 200])).toBe(full);
  });
});
