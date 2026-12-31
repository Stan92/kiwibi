import { ago } from './format';
import { mark, t } from './translation';

export type FleetState = 'good' | 'watch' | 'problem';
export type FleetReason = 'cuts' | 'onlineTime' | 'oldProgram' | 'oldSdk' | 'absent' | 'lowBattery' | 'crashes' | 'weakWifi';

export interface FleetThresholds {
  cutsPerDay: number;
  cutsPerWeek: number;
  onlinePercent: number;
  absentHours: number;
  batteryPercent: number;
  crashesPerWeek: number;
  /** En dBm, négatif : -75 par défaut. */
  weakWifiDbm: number;
}

export interface FleetDevice {
  id: string;
  name: string;
  placeId: string;
  online: boolean;
  lastSeenAt: string | null;
  state: FleetState;
  reasons: FleetReason[];
  cutsDay: number;
  cutsWeek: number;
  /** De 0 à 1, ou rien pour une carte vue depuis moins d'un jour. */
  onlineShare: number | null;
  version: string | null;
  newestVersion: string | null;
  sdk: string | null;
  battery: number | null;
  /** Redémarrages subis en 7 jours (SDK 0.9.0 et suivants). */
  crashes: number;
  /** La raison du dernier démarrage annoncé : « power_on », « crash »… */
  lastRestart: string | null;
  /** Le dernier signal Wi-Fi, en dBm. */
  wifi: number | null;
  startedAt: string | null;
}

export interface Fleet {
  thresholds: FleetThresholds;
  latestSdk: string;
  /** Les pires d'abord. */
  devices: FleetDevice[];
}

export const fleetStates: Record<FleetState, string> = {
  good: mark('Bon état'),
  watch: mark('À surveiller'),
  problem: mark('Problème'),
};

/** Chaque raison en clair, avec ses chiffres : « 7 coupures depuis hier ». */
export function reasonText(device: FleetDevice, reason: FleetReason, fleet: Fleet, now: number): string {
  const limits = fleet.thresholds;
  switch (reason) {
    case 'cuts':
      return device.cutsDay >= limits.cutsPerDay
        ? (device.cutsDay > 1 ? t('{{count}} coupures depuis hier', { count: device.cutsDay }) : t('{{count}} coupure depuis hier', { count: device.cutsDay }))
        : device.cutsWeek > 1 ? t('{{count}} coupures en 7 jours', { count: device.cutsWeek }) : t('{{count}} coupure en 7 jours', { count: device.cutsWeek });
    case 'onlineTime':
      return t('En ligne {{percent}} % de la semaine', { percent: Math.floor((device.onlineShare ?? 0) * 100) });
    case 'oldProgram':
      return t('Version {{version}}, la {{newest}} existe', { version: device.version, newest: device.newestVersion });
    case 'oldSdk':
      return t('SDK {{sdk}}, le {{latest}} existe', { sdk: device.sdk, latest: fleet.latestSdk });
    case 'absent':
      return t('Hors ligne, vue {{when}}', { when: ago(device.lastSeenAt, now) });
    case 'lowBattery':
      return t('Batterie à {{percent}} %', { percent: Math.round(device.battery ?? 0) });
    case 'crashes':
      return device.crashes > 1 ? t('{{count}} plantages en 7 jours', { count: device.crashes }) : t('{{count}} plantage en 7 jours', { count: device.crashes });
    case 'weakWifi':
      return t('Wi-Fi faible ({{dbm}} dBm)', { dbm: device.wifi });
  }
}

/** Les raisons d'un démarrage, telles que le SDK les annonce. */
export const restartReasons: Record<string, string> = {
  power_on: mark('mise sous tension'),
  software: mark('redémarrage demandé'),
  crash: mark('plantage'),
  watchdog: mark('programme bloqué'),
  brownout: mark('tension trop basse'),
  sleep: mark('réveil'),
  button: mark('bouton'),
  unknown: mark('raison inconnue'),
};

/** Le signal Wi-Fi en mots : au-dessus de -67 dBm il est bon, en dessous de -80 mauvais. */
export function wifiText(dbm: number): string {
  const quality = dbm >= -67 ? t('bon') : dbm >= -80 ? t('moyen') : t('faible');
  return t('{{dbm}} dBm ({{quality}})', { dbm, quality });
}

