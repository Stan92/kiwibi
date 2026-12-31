import { pastWorker } from './map';

describe('adresse du fond de carte', () => {
  it('est marquée pour passer à côté du programme de fond, sans casser ses propres réglages', () => {
    expect(pastWorker('https://tuiles.example/{z}/{x}/{y}.png')).toBe('https://tuiles.example/{z}/{x}/{y}.png?ngsw-bypass');
    expect(pastWorker('https://tuiles.example/{z}/{x}/{y}.png?key=abc')).toBe('https://tuiles.example/{z}/{x}/{y}.png?key=abc&ngsw-bypass');
  });
});
