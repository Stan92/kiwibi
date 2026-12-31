import { centerSquare } from './avatar';

describe('photo de profil', () => {
  it('garde le milieu de l\'image', () => {
    expect(centerSquare(400, 300)).toEqual({ x: 50, y: 0, side: 300 });
    expect(centerSquare(300, 500)).toEqual({ x: 0, y: 100, side: 300 });
    expect(centerSquare(200, 200)).toEqual({ x: 0, y: 0, side: 200 });
  });
});
