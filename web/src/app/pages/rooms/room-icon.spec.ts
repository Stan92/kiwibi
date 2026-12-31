import { iconFor } from './room-icon';

describe("L'icône d'une pièce", () => {
  it('suit le nom, sans regarder les accents ni les majuscules', () => {
    expect(iconFor('garage')).toBe('garage');
    expect(iconFor('Chambre de Zoé')).toBe('bedroom');
    expect(iconFor('Chambre d’enfant')).toBe('kids');
    expect(iconFor('Chambre des enfants')).toBe('kids');
    expect(iconFor('Sous-sol')).toBe('basement');
    expect(iconFor('ENTRÉE')).toBe('entrance');
  });

  it("ne la cherche qu'au début d'un mot", () => {
    expect(iconFor('Scave')).toBe('other');
    expect(iconFor('')).toBe('other');
  });
});
