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

test('au retour, l’accueil dit ce qui s’est passé, une seule fois', async ({ page }) => {
  const account = await signUp(page);
  const place = await account.addPlace('Maison');
  const [door, cellar, lamp] = await Promise.all(["Porte d'entrée", 'Cave', 'Lampe'].map((name) => account.addDevice(name, place.id)));
  await page.goto('/dashboard');
  await expect(page.getByRole('heading', { name: 'Accueil' })).toBeVisible();
  await expect(() => expect(sql(`SELECT count(*) FROM "Visits" v JOIN "AspNetUsers" u ON u."Id" = v."UserId" WHERE u."Email" = '${account.email}'`).toString()).toMatch(/^\s*1\s*$/m)).toPass();

  // Partie il y a dix heures ; depuis, la box a coupé et la porte s'est ouverte trois fois.
  sql(`
    UPDATE "Visits" SET "SeenAt" = now() - interval '10 hours' WHERE "UserId" = (SELECT "Id" FROM "AspNetUsers" WHERE "Email" = '${account.email}');
    UPDATE "Devices" SET "Category" = 'contact' WHERE "Id" = '${door.deviceId}';
    UPDATE "Devices" SET "Online" = true, "FirstSeenAt" = now(), "LastSeenAt" = now() WHERE "PlaceId" = '${place.id}';
    INSERT INTO "Outages" ("Id", "AccountId", "PlaceId", "Since", "EndedAt", "Devices", "Total", "Shared", "Cause")
    SELECT gen_random_uuid(), "AccountId", "Id", now() - interval '6 hours', now() - interval '315 minutes', ARRAY['${door.deviceId}', '${cellar.deviceId}', '${lamp.deviceId}'], 3, false, 'Network'
    FROM "Places" WHERE "Id" = '${place.id}';
    INSERT INTO "Events" ("Id", "AccountId", "DeviceId", "Type", "Signal", "Data", "At")
    SELECT gen_random_uuid(), "AccountId", "Id", 'Reported', 'window_open', '{}', now() - n * interval '1 hour' FROM "Devices", generate_series(1, 3) n WHERE "Id" = '${door.deviceId}'`);

  await page.reload();
  const card = page.getByRole('region', { name: 'Pendant votre absence' });
  await expect(card).toContainText("Maison : 3 appareils n'ont pas répondu");
  await expect(card).toContainText("pendant 45 minutes · Sans doute une coupure d'Internet");
  await expect(card).toContainText('3 fois, la dernière : ');
  await shot(page, 'absence');
  await page.emulateMedia({ colorScheme: 'dark' });
  await shot(page, 'absence-sombre');
  await page.emulateMedia({ colorScheme: 'light' });

  await card.getByRole('link', { name: "Porte d'entrée · Fenêtre ouverte" }).click();
  await expect(page).toHaveURL(/\/devices\/.*tab=journal/);
  await page.goto('/dashboard');
  await card.getByRole('button', { name: 'Vu' }).click();
  await expect(card).toHaveCount(0);
  await page.reload();
  await expect(page.getByRole('region', { name: 'Tout va bien' })).toBeVisible();
  await expect(card).toHaveCount(0);
});

test('la courbe montre ce qui est habituel à cette heure', async ({ page }) => {
  const account = await signUp(page);
  const place = await account.addPlace('Maison');
  const cellar = await account.addDevice('Cave', place.id);
  // L'humidité se tient entre 53 et 63 % depuis des semaines ; elle monte depuis cinq heures.
  sql(`
    INSERT INTO "Measurements" ("AccountId", "DeviceId", "MessageId", "Metric", "At", "Value", "ReceivedAt")
    SELECT "AccountId", "Id", md5(n::text), 'humidity', now() - n * interval '10 minutes', 58 + 2 * sin(n / 12.0) + greatest(0, 30 - n) * 0.5, now() FROM "Devices", generate_series(0, 200) n WHERE "Id" = '${cellar.deviceId}';
    INSERT INTO "LatestValues" ("AccountId", "DeviceId", "Metric", "Value", "At") SELECT "AccountId", "Id", 'humidity', 73, now() FROM "Devices" WHERE "Id" = '${cellar.deviceId}';
    INSERT INTO "UsualRanges" ("AccountId", "DeviceId", "Metric", "Hour", "Low", "High", "ComputedAt")
    SELECT "AccountId", "Id", 'humidity', h, 54 + sin(h / 4.0), 62 + sin(h / 4.0), now() FROM "Devices", generate_series(0, 23) h WHERE "Id" = '${cellar.deviceId}'`);
  await page.goto(`/devices/${cellar.deviceId}?tab=measures`);
  await expect(page.locator('.kb-chart path.usual')).toHaveCount(1);
  await expect(page.getByText("D'habitude à cette heure")).toBeVisible();
  await shot(page, 'habituel');
  await page.emulateMedia({ colorScheme: 'dark' });
  await shot(page, 'habituel-sombre');
  await page.locator('.kb-chart svg').focus();
  await page.keyboard.press('ArrowLeft');
  await expect(page.locator('.kb-tip')).toContainText("D'habitude : de ");
  await page.getByRole('button', { name: '30 jours' }).click();
  await expect(page.locator('.kb-chart path.line')).not.toHaveCount(0);
  await expect(page.locator('.kb-chart path.usual')).toHaveCount(0);
});

test("ce qui est inhabituel : voir la courbe, être prévenu, ou dire que c'est normal", async ({ page }) => {
  const account = await signUp(page);
  const place = await account.addPlace('Maison');
  const cellar = await account.addDevice('Cave', place.id);
  sql(`
    INSERT INTO "Measurements" ("AccountId", "DeviceId", "MessageId", "Metric", "At", "Value", "ReceivedAt")
    SELECT "AccountId", "Id", md5(m || n::text), m, now() - n * interval '10 minutes', v, now() FROM "Devices", generate_series(0, 100) n, (VALUES ('humidity', 74), ('temperature', 9)) x(m, v) WHERE "Id" = '${cellar.deviceId}';
    INSERT INTO "LatestValues" ("AccountId", "DeviceId", "Metric", "Value", "At") SELECT "AccountId", "Id", m, v, now() FROM "Devices", (VALUES ('humidity', 74), ('temperature', 9)) x(m, v) WHERE "Id" = '${cellar.deviceId}';
    INSERT INTO "UnusualValues" ("Id", "AccountId", "DeviceId", "Metric", "Side", "Since", "Value", "Low", "High")
    SELECT gen_random_uuid(), "AccountId", "Id", m, side, now(), v, low, high FROM "Devices",
      (VALUES ('humidity', 'Above', 74, 53, 62), ('temperature', 'Below', 9, 12, 14)) x(m, side, v, low, high) WHERE "Id" = '${cellar.deviceId}'`);
  await page.goto('/dashboard');
  const card = page.getByRole('region', { name: 'Inhabituel' });
  await expect(card).toContainText("Cave : plus humide que d'habitude");
  await expect(card).toContainText(/74\s%, d'habitude de 53 à 62\s% à cette heure · Maison/);
  await shot(page, 'inhabituel');
  await page.emulateMedia({ colorScheme: 'dark' });
  await shot(page, 'inhabituel-sombre');
  await page.emulateMedia({ colorScheme: 'light' });

  await card.getByRole('link', { name: "Cave : plus froid que d'habitude : Voir la courbe" }).click();
  await expect(page).toHaveURL(/tab=measures&metric=temperature/);
  await page.goto('/dashboard');

  // La fenêtre est déjà remplie ; la personne n'a qu'à relire.
  await card.getByRole('button', { name: "Cave : plus humide que d'habitude : Me prévenir" }).click();
  const dialog = page.getByRole('dialog');
  await expect(dialog.getByRole('spinbutton').first()).toHaveValue('67');
  await shot(page, 'inhabituel-prevenir');
  await dialog.getByRole('button', { name: 'Annuler' }).click();
  await expect(dialog).toBeHidden();

  await card.getByRole('button', { name: "Cave : plus froid que d'habitude : C'est normal" }).click();
  await expect(card).not.toContainText('plus froid');
  await card.getByRole('button', { name: "Cave : plus humide que d'habitude : C'est normal" }).click();
  await expect(card).toHaveCount(0);
});
