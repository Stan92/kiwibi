import { fillColumns } from './stack';

describe('cartes empilées', () => {
  it('met chaque carte dans la colonne la moins remplie', () => {
    expect(fillColumns([340, 190, 620, 140, 290, 160], 4)).toEqual([0, 1, 2, 3, 3, 1]);
  });

  it('garde l’ordre sur une seule colonne', () => {
    expect(fillColumns([340, 190, 620], 1)).toEqual([0, 0, 0]);
  });
});
