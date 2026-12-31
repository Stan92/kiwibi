import { describeBrowser } from './browser';

describe('navigateurs', () => {
  it('reconnaît ceux qui se font passer pour un autre', () => {
    const chrome = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0 Safari/537.36';
    expect(describeBrowser(chrome)).toEqual({ name: 'Chrome sur Windows', icon: 'bi-laptop' });
    expect(describeBrowser(`${chrome} Edg/140.0`).name).toBe('Edge sur Windows');
    expect(describeBrowser('Mozilla/5.0 (iPhone; CPU iPhone OS 19_0 like Mac OS X) Version/19.0 Mobile/15E148 Safari/604.1'))
      .toEqual({ name: 'Safari sur iPhone', icon: 'bi-phone' });
    expect(describeBrowser('Mozilla/5.0 (Linux; Android 16) Chrome/140.0 Mobile Safari/537.36').name).toBe('Chrome sur Android');
  });

  it('ne devine pas les autres', () => {
    expect(describeBrowser('curl/8.0')).toEqual({ name: 'Navigateur inconnu', icon: 'bi-globe' });
    expect(describeBrowser(null).name).toBe('Navigateur inconnu');
  });
});
