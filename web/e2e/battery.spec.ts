import { execFileSync } from 'node:child_process';
import { Page, expect, test } from '@playwright/test';
import { signUp } from './kiwibi';

const shot = async (page: Page, name: string) => {
  if (!process.env['SHOTS']) return;
  await page.waitForTimeout(500);
  await page.evaluate(() => scrollTo(0, 0));
  await page.screenshot({ path: `${process.env['SHOTS']}/${name}-${test.info().project.name}.png`, fullPage: true });
};

const sql = (text: string) => execFileSync('docker', ['exec', 'kiwibi-postgres', 'psql', '-U', 'kiwibi', '-d', 'kiwibi_e2e', '-v', 'ON_ERROR_STOP=1', '-c', text]);

/** Un niveau par demi-heure, relevé sur une vraie montre : une décharge complète, une recharge, puis celle en cours. */
const past = '91 86 78 76 75 74 72 70 66 61 51 45 41 38 35 30 25 16 9 5 4 1 30 60 81 95 96 95 95 94 94 94'.split(' ').map(Number);
const current = '94 86 78 76 75 74 72 70 66 61 50 45 42 39 35'.split(' ').map(Number);

function charge(deviceId: string, levels: number[]): void {
  // Entre deux demi-heures, un point toutes les dix minutes, comme une carte qui parle souvent.
  const points = levels.flatMap((level, i) => (i === levels.length - 1 ? [level] : [0, 1, 2].map((k) => level + ((levels[i + 1] - level) * k) / 3)));
  const rows = points.map((level, i) => `(${(points.length - 1 - i) * 10}, ${level.toFixed(1)})`).join(',');
  sql(`
    UPDATE "Devices" SET "Online" = true, "FirstSeenAt" = now(), "LastSeenAt" = now() WHERE "Id" = '${deviceId}';
    INSERT INTO "Measurements" ("AccountId", "DeviceId", "MessageId", "Metric", "At", "Value", "ReceivedAt")
    SELECT "AccountId", "Id", md5(m::text), 'battery', now() - m * interval '1 minute', v, now() FROM "Devices", (VALUES ${rows}) x(m, v) WHERE "Id" = '${deviceId}';
    INSERT INTO "LatestValues" ("AccountId", "DeviceId", "Metric", "Value", "At") SELECT "AccountId", "Id", 'battery', ${levels.at(-1)}, now() FROM "Devices" WHERE "Id" = '${deviceId}'`);
}

test('une batterie qui se vide dit quand elle sera vide, et prévient avant', async ({ page }) => {
  const account = await signUp(page);
  const place = await account.addPlace('Maison');
  const watch = await account.addDevice('Montre', place.id);
  charge(watch.deviceId, [...past, ...current]);

  await page.goto(`/devices/${watch.deviceId}?tab=measures`);
  const outlook = page.locator('.kb-outlook');
  await expect(outlook).toContainText('Vide dans environ 3 heures');
  await expect(outlook).toContainText("D'après sa dernière décharge complète, le ");
  await expect(page.locator('.kb-chart path.ahead')).toHaveCount(1);
  await expect(page.getByText('Prévu', { exact: true })).toBeVisible();
  await shot(page, 'batterie');
  await page.emulateMedia({ colorScheme: 'dark' });
  await shot(page, 'batterie-sombre');
  await page.emulateMedia({ colorScheme: 'light' });

  // La fenêtre est déjà remplie ; on choisit seulement combien de temps avant.
  await outlook.getByRole('button', { name: 'Me prévenir avant' }).click();
  const dialog = page.getByRole('dialog');
  await expect(dialog.getByRole('button', { name: 'Une batterie sera bientôt vide' })).toHaveAttribute('aria-pressed', 'true');
  await expect(dialog.getByRole('button', { name: '2 heures avant', exact: true })).toHaveAttribute('aria-pressed', 'true');
  await dialog.getByRole('button', { name: '6 heures avant', exact: true }).click();
  await expect(dialog.getByText('Montre : Batterie vide dans moins de 6 heures')).toBeVisible();
  await shot(page, 'batterie-regle');
  await dialog.getByRole('button', { name: 'Ajouter' }).click();
  await expect(dialog).toBeHidden();

  await page.goto('/alerts');
  await expect(page.getByText('Batterie vide dans moins de 6 heures').first()).toBeVisible();
  // Le guetteur passe toutes les dix secondes.
  await expect(async () => {
    await page.goto('/dashboard');
    await expect(page.getByText(/Batterie vide dans moins de 6 heures \(35\s%\)/).first()).toBeVisible({ timeout: 2_000 });
  }).toPass({ timeout: 40_000 });
});

test("l'accueil le dit avant la fin, et Kiwibi se tait tant qu'il n'a pas appris", async ({ page }) => {
  const account = await signUp(page);
  const place = await account.addPlace('Maison');
  const [watch, lamp] = [await account.addDevice('Montre', place.id), await account.addDevice('Lampe de poche', place.id)];
  charge(watch.deviceId, [...past, ...current, 30, 27]);
  charge(lamp.deviceId, current);

  await page.goto('/dashboard');
  const line = page.getByRole('listitem').filter({ hasText: 'Montre : batterie vide dans environ 2 heures' });
  await expect(line).toBeVisible();
  await expect(page.getByText(/Lampe de poche : batterie/)).toHaveCount(0);
  await shot(page, 'batterie-accueil');

  await page.goto(`/devices/${lamp.deviceId}?tab=measures`);
  await expect(page.locator('.kb-outlook')).toContainText('Pas encore de prévision');
  await expect(page.locator('.kb-outlook').getByRole('button')).toHaveCount(0);
  await expect(page.locator('.kb-chart path.ahead')).toHaveCount(0);
  await shot(page, 'batterie-apprend');
});
