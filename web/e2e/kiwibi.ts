import { CDPSession, Locator, Page, expect } from '@playwright/test';
import { spawn } from 'node:child_process';
import { createHmac, randomUUID } from 'node:crypto';
import { mkdtempSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { intakePort, intakeWebPort } from '../playwright.config';

export const password = 'Mot-de-passe-2-test';
export const newEmail = () => `${randomUUID()}@example.com`;

interface DeviceKey {
  deviceId: string;
  key: string;
  connection: string | null;
}

/** Un compte neuf, créé sans passer par les écrans : chaque essai a le sien et ne gêne pas les autres. */
export async function signUp(page: Page) {
  const email = newEmail();
  // Le ticket du formulaire, que la page reçoit avec ses options : sans lui, l'inscription est refusée.
  const { form } = await (await page.request.get('/api/auth/options')).json();
  const answer = await page.request.post('/api/auth/register', {
    data: { displayName: 'Dominique Durand', accountName: 'Famille Durand', email, password, form },
  });
  expect(answer.ok()).toBe(true);
  const { accessToken } = await answer.json();
  const post = async <T>(url: string, data: object): Promise<T> => {
    const made = await page.request.post(url, { data, headers: { Authorization: `Bearer ${accessToken}` } });
    expect(made.ok(), `${url} : ${made.status()}`).toBe(true);
    return made.status() === 204 ? (undefined as T) : made.json();
  };
  return {
    email,
    post,
    put: async (url: string, data: object) => {
      const put = await page.request.put(url, { data, headers: { Authorization: `Bearer ${accessToken}` } });
      expect(put.ok(), `${url} : ${put.status()}`).toBe(true);
    },
    addPlace: (name: string, position: object | null = null) => post<{ id: string }>('/api/places', { name, position }),
    addRoom: (name: string, placeId: string) => post<{ id: string }>('/api/rooms', { name, placeId }),
    addDevice: (name: string, placeId: string, roomId: string | null = null) => post<DeviceKey>('/api/devices', { name, placeId, position: null, roomId }),
    addCamera: (name: string, placeId: string) => post<DeviceKey>('/api/devices', { name, placeId, position: null, category: 'camera' }),
    /** Range les objets d'une carte, une fois qu'elle les a annoncés. */
    putObjects: async (deviceId: string, roomId: string) => {
      const headers = { Authorization: `Bearer ${accessToken}` };
      let objects: string[] = [];
      await expect(async () => {
        const things: { deviceId: string; element: string | null }[] = await (await page.request.get('/api/rooms/things', { headers })).json();
        objects = things.flatMap((one) => (one.deviceId === deviceId && one.element ? [one.element] : []));
        expect(objects.length).toBeGreaterThan(0);
      }).toPass({ timeout: 30_000 });
      for (const element of objects) {
        const put = await page.request.put(`/api/devices/${deviceId}/room`, { data: { roomId, element }, headers });
        expect(put.ok()).toBe(true);
      }
    },
    /** Refusé tant que la carte n'a pas dit qu'elle sait le faire, ce qui vient juste après sa description. */
    addFavorite: (deviceId: string, type: string) =>
      expect(async () => void (await post<unknown>('/api/favorites', { deviceId, type }))).toPass({ timeout: 30_000 }),
    /** Un accueil composé de ces seuls widgets. */
    setHome: async (widgets: object[]) => {
      const put = await page.request.put('/api/me/home', { data: { widgets, follows: [] }, headers: { Authorization: `Bearer ${accessToken}` } });
      expect(put.ok()).toBe(true);
    },
    /** Un écran mural sur ces lieux, et le lien que la tablette ouvrirait. */
    /** Un écran : l'heure, « À voir », puis un widget par lieu. */
    addWall: async (name: string, placeIds: string[], settings: object = {}) => {
      const wall = await post<{ id: string }>('/api/walls', {
        name, commands: false, nightFrom: null, nightTo: null,
        widgets: [{ kind: 'clock', size: 2 }, { kind: 'troubles', size: 2 }, ...placeIds.map((placeId) => ({ kind: 'place', size: 4, placeId }))],
        ...settings,
      });
      const { code } = await post<{ code: string }>(`/api/walls/${wall.id}/link`, {});
      return { id: wall.id, address: `/wall#${code}` };
    },
    addScene: (placeId: string, name: string, icon: string, steps: { deviceId: string; type: string; data: object }[]) =>
      post<{ id: string }>('/api/scenes', { placeId, name, icon, steps }),
    unlinkWall: (id: string) => post<unknown>(`/api/walls/${id}/unlink`, {}),
    /** Une commande programmée, à l'heure de Paris. */
    addSchedule: (deviceId: string, type: string, data: object, days: string, time: string) =>
      post<unknown>(`/api/devices/${deviceId}/schedules`, { type, data, date: null, days, time, timeZone: 'Europe/Paris' }),
  };
}

export async function logIn(page: Page, email: string, secret = password) {
  await page.getByLabel('Adresse e-mail').fill(email);
  await page.getByLabel('Mot de passe', { exact: true }).fill(secret);
  await page.getByRole('button', { name: 'Se connecter', exact: true }).click();
}

/** Sur mobile, le menu est d'abord à ouvrir. */
export async function openMenu(page: Page) {
  await page.getByRole('button', { name: 'Mon profil' }).waitFor();
  const menu = page.getByRole('button', { name: 'Menu', exact: true });
  if (await menu.isVisible()) await menu.click();
}

export async function goTo(page: Page, name: string) {
  await openMenu(page);
  const menu = page.getByRole('navigation', { name: 'Menu principal' });
  const manage = menu.getByRole('button', { name: 'Gérer' });
  if (managed.includes(name) && (await manage.getAttribute('aria-expanded')) === 'false') await manage.click();
  await menu.getByRole('link', { name }).click();
}

/** Les pages rangées sous « Gérer ». */
const managed = ['Modes de la maison', 'Utilisateurs', 'Connexions', 'Écrans muraux', 'Intégrations', 'État du parc', 'Historique', 'Corbeille'];

/** Attend que la carte se soit décrite elle-même : la partie technique de sa page, repliée, le dit. */
export async function described(page: Page, ...more: string[]) {
  for (const text of ['annoncées par la carte elle-même', ...more]) await expect(page.locator('.kb-tech')).toContainText(text, { timeout: 20_000 });
}

/** Un geste du bouton « … » d'une ligne ou d'un réglage. Son menu s'ouvre hors de la ligne. */
export async function choose(row: Locator, gesture: string | RegExp) {
  await row.getByRole('button', { name: /^Autres actions/ }).click();
  const [page, name] = [row.page(), gesture];
  await page.locator('.dropdown-menu').filter({ visible: true }).getByRole('button', { name }).or(page.locator('.dropdown-menu').getByRole('link', { name })).click();
}

/** Une carte simulée, branchée au vrai Mosquitto. Rend de quoi la débrancher. */
/** Ouvre une rubrique de la page d'un appareil. */
export async function openTab(page: Page, name: string) {
  await page.getByRole('tablist', { name: "Rubriques de l'appareil" }).getByRole('tab', { name }).click({ timeout: 15_000 });
}

/** Les commandes d'un appareil, toutes visibles : sur téléphone, ses fonctions sont repliées sauf la première. */
export async function openOrders(page: Page) {
  await openTab(page, 'Commandes');
  // La rubrique nommée : celle d'avant peut être encore à l'écran, avec ses propres cartes.
  await expect(page.getByRole('tabpanel', { name: 'Commandes' }).getByRole('region').first()).toBeVisible({ timeout: 15_000 });
  for (const fold of await page.getByRole('button', { name: /^(Ouvrir|Replier) / }).filter({ visible: true }).all()) {
    if ((await fold.getAttribute('aria-expanded')) === 'false') await fold.click();
    await expect(fold).toHaveAttribute('aria-expanded', 'true');
  }
}

/** « Événements » ou « Commandes envoyées », dans le journal d'un appareil. */
export async function openJournal(page: Page, name: string) {
  await openTab(page, 'Journal');
  await page.getByRole('tab', { name }).click();
}

export function plugIn({ deviceId, key }: DeviceKey, contract?: string, person = false, live = false): () => void {
  const card = spawn('dotnet', [
    '../tools/Kiwibi.Simulator/bin/Debug/net10.0/Kiwibi.Simulator.dll',
    '--device', deviceId, '--key', key, '--root', 'kiwibi-e2e', '--interval', '1',
    // La carte se décrit elle-même : rien de ce qu'elle annonce n'est au catalogue.
    ...(contract ? ['--contract', contract] : []),
    // La photo demandée arrive comme une personne détectée.
    ...(person ? ['--person', 'oui'] : []),
    ...(live ? ['--live', 'oui'] : []),
  ], { stdio: 'ignore' });
  return () => void card.kill();
}

/** « Ajouter », puis ce que l'on ajoute. */
export async function addThing(page: Page, name: 'Une carte Kiwibi' | 'Un capteur du commerce' | 'Zigbee2MQTT' | 'Un serveur LoRaWAN' | 'Une machine Modbus') {
  await page.getByRole('button', { name: 'Ajouter', exact: true }).click();
  await page.getByRole('dialog', { name: 'Que voulez-vous ajouter ?' }).getByRole('button', { name }).click();
}

/** Un faux Zigbee2MQTT, relié avec les accès que Kiwibi vient de donner. Rend de quoi l'arrêter. */
export function startZigbee(user: string, password: string) {
  const home = spawn('dotnet', [
    '../tools/Kiwibi.Simulator/bin/Debug/net10.0/Kiwibi.Simulator.dll', '--zigbee', user, '--key', password,
    '--port', `${intakePort}`, '--list', '../tests/Kiwibi.Tests/Fixtures/zigbee2mqtt-devices.json',
  ], { stdio: 'ignore' });
  return () => void home.kill();
}

/** Une fausse prise Shelly, reliée de même. Coupée, elle se reconnecte seule. */
export function startPlug(user: string, password: string) {
  const plug = spawn('dotnet', [
    '../tools/Kiwibi.Simulator/bin/Debug/net10.0/Kiwibi.Simulator.dll', '--plug', user, '--key', password, '--port', `${intakePort}`,
  ], { stdio: 'ignore' });
  return () => void plug.kill();
}

/** Un faux serveur LoRaWAN, qui envoie par le web pour ses trois capteurs. */
export function startLorawan(user: string, password: string, server: 'chirpstack' | 'actility' | 'things') {
  const lorawan = spawn('dotnet', [
    '../tools/Kiwibi.Simulator/bin/Debug/net10.0/Kiwibi.Simulator.dll', '--lorawan', user, '--key', password,
    '--url', `http://127.0.0.1:${intakeWebPort}`, '--server', server, '--interval', '2',
  ], { stdio: 'ignore' });
  return () => void lorawan.kill();
}

/** Un vrai boîtier, relié par le code de connexion de sa carte, et une fausse machine Modbus sur son réseau. */
export function startBox(connection: string, port: number) {
  const machine = spawn('dotnet', ['../tools/Kiwibi.Simulator/bin/Debug/net10.0/Kiwibi.Simulator.dll', '--modbus', `${port}`], { stdio: 'ignore' });
  const folder = mkdtempSync(join(tmpdir(), 'kiwibi-box-'));
  const box = spawn('dotnet', ['bin/Debug/net10.0/Kiwibi.Gateway.dll'], {
    cwd: '../src/Kiwibi.Gateway', stdio: 'ignore',
    env: { ...process.env, Kiwibi__DataDirectory: folder, Kiwibi__Machines__Code: connection, Kiwibi__Machines__Hosts__0: `127.0.0.1:${port}`, Kiwibi__Machines__Writes: 'true' },
  });
  return {
    /** Ses fils débranchés. */
    unplug: () => void machine.kill(),
    stop: () => {
      machine.kill();
      box.once('exit', () => rmSync(folder, { recursive: true, force: true }));
      box.kill();
    },
  };
}

/** Le code à six chiffres que montrerait l'application du téléphone (RFC 6238). */
export function twoFactorCode(key: string, at = Date.now()): string {
  const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';
  const bits = [...key.replace(/\s/g, '').toUpperCase()].map((c) => alphabet.indexOf(c).toString(2).padStart(5, '0')).join('');
  const secret = Buffer.from(bits.match(/.{8}/g)!.map((byte) => parseInt(byte, 2)));
  const counter = Buffer.alloc(8);
  counter.writeBigUInt64BE(BigInt(Math.floor(at / 30_000)));
  const hash = createHmac('sha1', secret).update(counter).digest();
  const number = hash.readUInt32BE(hash[hash.length - 1] & 15) & 0x7fffffff;
  return String(number % 1_000_000).padStart(6, '0');
}

/** Confie au compte une clé de Claude, acceptée par le faux service. */
export async function addKey(page: Page, key: string) {
  await page.goto('/account?tab=apps');
  const card = page.getByRole('region', { name: 'Intelligence artificielle' });
  await card.getByLabel('Clé API').first().fill(key);
  await card.getByRole('button', { name: 'Enregistrer' }).first().click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Votre mot de passe Kiwibi').fill(password);
  await dialog.getByRole('button', { name: 'Enregistrer' }).click();
  await expect(dialog).toBeHidden();
  return card;
}

/** Tape « 18:30 » dans un sélecteur d'heure (kiwibi-time), nommé par son groupe. */
export async function setTime(time: Locator, value: string) {
  const [hours, minutes] = value.split(':');
  await time.getByLabel('Heures').fill(hours);
  await time.getByLabel('Minutes').fill(minutes);
  await time.getByLabel('Minutes').press('Tab');
}

/** L'heure affichée par un sélecteur d'heure : « 18:30 », vide s'il n'y en a pas. */
export async function timeOf(time: Locator): Promise<string> {
  const [hours, minutes] = [await time.getByLabel('Heures').inputValue(), await time.getByLabel('Minutes').inputValue()];
  return hours || minutes ? `${hours}:${minutes}` : '';
}

/** Un authentificateur de téléphone simulé par Chromium : il crée et utilise les clés comme Face ID. */
export async function virtualAuthenticator(client: CDPSession): Promise<void> {
  await client.send('WebAuthn.enable');
  await client.send('WebAuthn.addVirtualAuthenticator', {
    options: {
      protocol: 'ctap2', transport: 'internal', hasResidentKey: true, hasUserVerification: true,
      isUserVerified: true, automaticPresenceSimulation: true,
    },
  });
}

/** Ouvre la fenêtre d'une nouvelle règle d'alerte, depuis la page « Alertes ». */
export async function openRule(page: Page) {
  if (!page.url().endsWith('/alerts')) await page.goto('/alerts');
  await page.getByRole('button', { name: 'Ajouter une règle' }).click();
}

/** La réponse choisie à une question posée en boutons. */
export const answer = (at: Page | Locator, question: string): Locator => at.getByRole('group', { name: question }).locator('[aria-pressed="true"]');

/** « Trouver une idée », jusqu'aux réglages de celle-ci. Les cartes viennent de se brancher : elle n'apparaît qu'une fois leurs appareils connus. */
export async function openIdea(page: Page, name: string, from = '/automations'): Promise<Locator> {
  const dialog = page.getByRole('dialog');
  await expect(async () => {
    await page.goto(from);
    await page.getByRole('button', { name: 'Trouver une idée' }).click({ timeout: 2_000 });
    await dialog.getByRole('button', { name, exact: true }).click({ timeout: 2_000 });
  }).toPass({ timeout: 40_000 });
  return dialog;
}

/** Ouvre la fenêtre d'une nouvelle règle d'alerte quand le lieu a une mesure à surveiller : sa carte doit en avoir envoyé une. */
export async function openRuleWithMeasures(page: Page) {
  const dialog = page.getByRole('dialog');
  await expect(async () => {
    await openRule(page);
    try {
      // Tant que ce que les appareils annoncent n'est pas lu, rien n'est grisé.
      await expect(dialog.getByRole('group', { name: 'De quoi voulez-vous être prévenu ?' })).not.toHaveAttribute('aria-busy', 'true');
      await expect(dialog.getByRole('button', { name: 'Une mesure dépasse une valeur' })).toBeEnabled({ timeout: 2_000 });
    } catch (e) {
      await dialog.getByRole('button', { name: 'Annuler' }).click();
      await expect(dialog).toBeHidden();
      throw e;
    }
  }).toPass({ timeout: 30_000 });
}
