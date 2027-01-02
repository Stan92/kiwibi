import { fileNameOf } from '../../core/download';
import { exportDays } from './export-dialog';

describe('export des mesures', () => {
  it('le mois dernier va de son premier à son dernier jour, même en janvier', () => {
    expect(exportDays('month', new Date(2027, 0, 2, 10))).toEqual({ from: '2026-12-01', to: '2026-12-31' });
    expect(exportDays('month', new Date(2027, 2, 31, 10))).toEqual({ from: '2027-02-01', to: '2027-02-28' });
  });

  it('sept jours comprennent aujourd\'hui', () => {
    expect(exportDays('week', new Date(2027, 0, 2, 10))).toEqual({ from: '2026-12-27', to: '2027-01-02' });
  });

  it('le nom du fichier garde ses accents', () => {
    expect(fileNameOf("attachment; filename=\"=?utf-8?B?x?=\"; filename*=UTF-8''Kiwibi%20-%20R%C3%A9serve.xlsx")).toBe('Kiwibi - Réserve.xlsx');
    expect(fileNameOf(null)).toBe('kiwibi');
  });
});
