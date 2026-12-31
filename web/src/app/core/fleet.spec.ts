import { Fleet, FleetDevice, reasonText, wifiText } from './fleet';

describe('état du parc', () => {
  const now = Date.parse('2026-12-24T12:00:00Z');
  const device: FleetDevice = {
    id: 'lampe', name: 'Lampe', placeId: 'p', online: false, lastSeenAt: '2026-12-22T12:00:00Z', state: 'problem',
    reasons: [], cutsDay: 6, cutsWeek: 9, onlineShare: 0.826, version: '1.0.0', newestVersion: '1.2.0', sdk: '0.7.0', battery: 12.4,
    crashes: 4, lastRestart: 'crash', wifi: -82, startedAt: null,
  };
  const fleet: Fleet = {
    thresholds: { cutsPerDay: 5, cutsPerWeek: 10, onlinePercent: 90, absentHours: 24, batteryPercent: 20, crashesPerWeek: 3, weakWifiDbm: -75 },
    latestSdk: '0.8.0', devices: [device],
  };

  it('dit chaque raison avec ses chiffres', () => {
    expect(reasonText(device, 'cuts', fleet, now)).toBe('6 coupures depuis hier');
    expect(reasonText({ ...device, cutsDay: 1, cutsWeek: 12 }, 'cuts', fleet, now)).toBe('12 coupures en 7 jours');
    expect(reasonText(device, 'onlineTime', fleet, now)).toBe('En ligne 82 % de la semaine');
    expect(reasonText(device, 'oldProgram', fleet, now)).toBe('Version 1.0.0, la 1.2.0 existe');
    expect(reasonText(device, 'oldSdk', fleet, now)).toBe('SDK 0.7.0, le 0.8.0 existe');
    expect(reasonText(device, 'absent', fleet, now)).toBe('Hors ligne, vue il y a 2 j');
    expect(reasonText(device, 'lowBattery', fleet, now)).toBe('Batterie à 12 %');
    expect(reasonText(device, 'crashes', fleet, now)).toBe('4 plantages en 7 jours');
    expect(reasonText(device, 'weakWifi', fleet, now)).toBe('Wi-Fi faible (-82 dBm)');
  });

  it('dit si le signal Wi-Fi est bon', () => {
    expect(wifiText(-60)).toBe('-60 dBm (bon)');
    expect(wifiText(-75)).toBe('-75 dBm (moyen)');
    expect(wifiText(-85)).toBe('-85 dBm (faible)');
  });
});
