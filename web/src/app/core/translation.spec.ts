import { unbroken } from './translation';

describe('les espaces du français', () => {
  it('ne laissent ni guillemet ni ponctuation seuls à la ligne', () => {
    expect(unbroken('Passer en « {{name}} » ?')).toBe('Passer en «\u00a0{{name}}\u00a0»\u00a0?');
    expect(unbroken('Envoyé : 3 commandes')).toBe('Envoyé\u00a0: 3 commandes');
    expect(unbroken('Un texte simple, à 12:00')).toBe('Un texte simple, à 12:00');
  });
});
