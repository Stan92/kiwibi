import { describe, expect, it } from 'vitest';
import { HelpDeviceContext, deviceSummary } from './help';

const device = (known: Partial<HelpDeviceContext>): HelpDeviceContext => ({
  id: 'a1', model: null, category: null, version: null, sdk: null, online: false, lastSeenAt: null,
  cause: null, cardError: null, cardErrorCount: null, wifi: null, ...known,
});

describe('deviceSummary', () => {
  it('ne garde que ce qui est connu', () => {
    expect(deviceSummary(device({ model: 'montre', version: '1.2.0', sdk: '0.10.0' }))).toBe('montre · 1.2.0 · SDK 0.10.0');
  });

  it('est vide pour une carte jamais connectée', () => {
    expect(deviceSummary(device({}))).toBe('');
  });
});
