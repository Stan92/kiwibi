import { Device } from './models';
import { dateFormat } from './locale';
import { t } from './translation';

const moment = dateFormat({ dateStyle: 'short', timeStyle: 'short' });

/** « 17/12/2026 15:41 », à l'heure de ce navigateur. */
export const dateTime = (date: string): string => moment().format(new Date(date));
const clock = dateFormat({ timeStyle: 'short' });

/** « 08:12 ». */
export const time = (date: string): string => clock().format(new Date(date));

const dayFormat = dateFormat({ dateStyle: 'medium' });

/** « 24 déc. 2026 » pour un instant, à l'heure de ce navigateur. */
export const dateOnly = (date: string): string => dayFormat().format(new Date(date));

/** « 24 déc. 2026 » pour le jour « 2026-12-24 ». */
export const day = (date: string): string => dayFormat().format(new Date(`${date}T00:00`));

/**
 * La période qui va du jour « from » au jour « to » compris (« 2026-12-18 », à l'heure de ce navigateur), en instants
 * pour le serveur : « to » y devient le début du lendemain, que le serveur exclut. Un jour vide ne limite rien.
 */
export function periodOf(from: string, to: string): { from?: string; to?: string } {
  const start = (day: string, plus: number): string => {
    const date = new Date(`${day}T00:00`);
    date.setDate(date.getDate() + plus);
    return date.toISOString();
  };
  return { ...(from && { from: start(from, 0) }), ...(to && { to: start(to, 1) }) };
}

/** « il y a 12 s ». Une date un peu en avance, à cause d'une horloge décalée, vaut « à l'instant ». */
export function ago(date: string | null, now: number): string {
  if (!date) return t('jamais');
  const seconds = Math.floor((now - Date.parse(date)) / 1000);
  if (seconds < 5) return t("à l'instant");
  if (seconds < 60) return t('il y a {{seconds}} s', { seconds });
  if (seconds < 3600) return t('il y a {{minutes}} min', { minutes: Math.floor(seconds / 60) });
  if (seconds < 86_400) return t('il y a {{hours}} h', { hours: Math.floor(seconds / 3600) });
  return t('il y a {{days}} j', { days: Math.floor(seconds / 86_400) });
}

/** Un appareil du commerce qui se commande, ou Zigbee2MQTT : muet, il est hors ligne, pas seulement silencieux. */
export const answers = (device: Partial<Pick<Device, 'kind' | 'elements'>>): boolean =>
  device.kind?.category === 'gateway' || !!device.elements?.some((e) => e.orders?.length);

/** « En ligne », « Hors ligne » (« Silencieux » pour un capteur du commerce), ou « Non reliée » si aucune carte ne peut plus se connecter sous ce nom. */
export const stateOf = (device: Pick<Device, 'online' | 'linked' | 'bought'> & Partial<Pick<Device, 'kind' | 'elements' | 'lastSeenAt'>>): string =>
  device.online ? t('En ligne') : device.kind?.category === 'gateway' && device.bought && device.lastSeenAt === null ? t('Jamais connecté') : device.bought && !answers(device) ? t('Silencieux') : device.linked ? t('Hors ligne') : t('Non reliée');
