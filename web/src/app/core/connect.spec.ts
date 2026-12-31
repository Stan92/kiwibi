import { connectCode, connectLink } from './connect';

describe('QR code d\'une nouvelle carte', () => {
  const code = 'mqtts://d-abc:cle@mqtt.example:8883/kiwibi#Q2VydGlmaWNhdA==';

  it('porte le code après « # », que le navigateur garde pour lui', () => {
    const link = connectLink('https://kiwibi.example', code)!;
    expect(link.startsWith('https://kiwibi.example/connect#')).toBe(true);
    expect(link.split('#')).toHaveLength(2);
    expect(connectCode(decodeURIComponent(new URL(link).hash.slice(1)))).toBe(code);
  });

  it('n\'est pas proposé si le code est trop long pour être scanné', () => {
    expect(connectLink('https://kiwibi.example', code + 'A'.repeat(1500))).toBeNull();
  });

  it('refuse ce qui n\'est pas un code de connexion', () => {
    expect(connectCode(null)).toBeNull();
    expect(connectCode('https://ailleurs.example')).toBeNull();
  });
});
