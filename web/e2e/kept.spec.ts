import { execFileSync } from 'node:child_process';
import { Page, expect, test } from '@playwright/test';
import { signUp } from './kiwibi';

/** Écrit dans la base des essais, et seulement elle : la journée passée d'une sonde ne se joue pas en direct. */
const sql = (text: string) => execFileSync('docker', ['exec', 'kiwibi-postgres', 'psql', '-U', 'kiwibi', '-d', 'kiwibi_e2e', '-v', 'ON_ERROR_STOP=1', '-c', text]);

/** Pour regarder l'écran : la fenêtre met un instant à apparaître. */
const shot = async (page: Page, name: string) => {
  if (!process.env['SHOTS']) return;
  await page.waitForTimeout(600);
  await page.screenshot({ path: `${process.env['SHOTS']}/${name}-${test.info().project.name}.png` });
};

/** Une mesure toutes les cinq minutes depuis deux jours, sauf de dix à sept heures avant maintenant quand il y a un trou. */
function measured(device: string, hole: boolean): void {
  sql(`INSERT INTO "Measurements" ("DeviceId", "MessageId", "Metric", "At", "AccountId", "Value", "ReceivedAt")
    SELECT d."Id", gen_random_uuid()::text, 'temperature', now() - m * interval '1 minute', d."AccountId", 4 + sin(m / 90.0), now()
    FROM "Devices" d, generate_series(1, 2880, 5) m WHERE d."Id" = '${device}' ${hole ? 'AND m NOT BETWEEN 420 AND 600' : ''}`);
  sql(`INSERT INTO "LatestValues" ("AccountId", "DeviceId", "Metric", "Value", "At") SELECT "AccountId", "Id", 'temperature', 4.1, now() FROM "Devices" WHERE "Id" = '${device}'`);
}

test('savoir quelles mesures manquent, et pourquoi', async ({ page }) => {
  const account = await signUp(page);
  const place = (await account.addPlace('Magasin')).id;
  const device = (await account.addDevice('Chambre froide', place)).deviceId;
  measured(device, true);
  sql(`INSERT INTO "Events" ("Id", "At", "AccountId", "DeviceId", "Type", "Data")
    SELECT gen_random_uuid(), now() - h * interval '1 hour', "AccountId", "Id", t, '{}' FROM "Devices", (VALUES (9.9, 'Offline'), (7, 'Online')) v(h, t) WHERE "Id" = '${device}'`);

  await page.goto(`/devices/${device}?tab=measures`);
  const card = page.getByRole('region', { name: 'Mesures' });
  await expect(card.getByText(/Il manque 3 h 0\d de mesures\./)).toBeVisible();
  // Le trou est rayé, et dit sa cause quand on le montre.
  const hole = card.locator('svg .hole');
  await expect(hole).toHaveCount(1);
  await hole.hover();
  await expect(card.locator('.kb-tip')).toContainText('Pas de mesure');
  await expect(card.locator('.kb-tip')).toContainText("L'appareil était hors ligne.");
  if (process.env['SHOTS']) await card.screenshot({ path: `${process.env['SHOTS']}/trou-${test.info().project.name}.png` });

  await card.getByRole('button', { name: 'Voir Mesures gardées' }).click();
  const dialog = page.getByRole('dialog');
  await expect(page.locator('.modal.show')).toBeVisible();
  await expect(dialog.getByRole('listitem').filter({ hasText: "L'appareil était hors ligne." })).toBeVisible();
  await expect(dialog).toContainText('Environ une mesure toutes les 5 minutes');
  await shot(page, 'gardees');
  await dialog.getByRole('button', { name: '7 jours' }).click();
  await expect(dialog.getByText('540', { exact: true })).toBeVisible();
  await dialog.getByRole('button', { name: 'Fermer' }).last().click();
  await expect(dialog).toBeHidden();
});

test('rien ne manque', async ({ page }) => {
  const account = await signUp(page);
  const device = (await account.addDevice('Réserve', (await account.addPlace('Magasin')).id)).deviceId;
  measured(device, false);
  await page.goto(`/devices/${device}?tab=measures`);
  await expect(page.getByText('Aucune mesure ne manque.')).toBeVisible();
  await expect(page.locator('svg .hole')).toHaveCount(0);
});

test('exporter les mesures de deux appareils', async ({ page }) => {
  const account = await signUp(page);
  const place = (await account.addPlace('Magasin')).id;
  const cold = (await account.addDevice('Chambre froide', place)).deviceId;
  const other = (await account.addDevice('Réserve', place)).deviceId;
  await account.addDevice('Sans mesure', place);
  measured(cold, true);
  measured(other, false);

  await page.goto(`/devices/${cold}?tab=measures`);
  await page.getByRole('button', { name: 'Exporter', exact: true }).click();
  const dialog = page.getByRole('dialog');
  await expect(dialog.getByRole('checkbox')).toBeChecked();
  await dialog.getByRole('button', { name: 'Ajouter un autre appareil' }).click();
  await expect(dialog.getByRole('button', { name: 'Sans mesure' })).toHaveCount(0);
  await dialog.getByRole('button', { name: 'Réserve' }).click();
  await expect(dialog.getByText('Toutes ses mesures')).toBeVisible();
  await shot(page, 'export');

  // Rien de coché, puis deux dates vides : la fenêtre le dit, sans rien envoyer.
  await dialog.getByRole('button', { name: 'Retirer Réserve' }).click();
  await dialog.getByRole('checkbox').uncheck();
  await dialog.getByRole('button', { name: 'Télécharger' }).click();
  await expect(dialog.getByRole('alert')).toContainText('Choisissez au moins une mesure.');
  await dialog.getByRole('checkbox').check();
  await dialog.getByRole('button', { name: 'Deux dates' }).click();
  await dialog.getByRole('button', { name: 'Télécharger' }).click();
  await expect(dialog.getByRole('alert')).toContainText('Choisissez les deux dates.');

  await dialog.getByRole('button', { name: '7 jours' }).click();
  const downloading = page.waitForEvent('download');
  await dialog.getByRole('button', { name: 'Télécharger' }).click();
  expect((await downloading).suggestedFilename()).toMatch(/^Kiwibi - Chambre froide - \d{4}-\d\d-\d\d - \d{4}-\d\d-\d\d\.xlsx$/);
  await expect(dialog).toBeHidden();
  await expect(page.getByText('Le fichier est dans vos téléchargements.')).toBeVisible();
});

test('un rapport PDF, avec son propre logo', async ({ page }) => {
  const account = await signUp(page);
  const device = (await account.addDevice('Chambre froide', (await account.addPlace('Magasin')).id)).deviceId;
  measured(device, true);

  await page.goto('/account');
  const card = page.getByRole('region', { name: 'Logo de vos rapports' });
  await card.getByLabel('Fichier du logo').setInputFiles({ name: 'logo.png', mimeType: 'image/png', buffer: Buffer.from('pas une image') });
  await expect(card.getByRole('alert')).toContainText('Cette image ne peut pas être lue.');
  await card.getByLabel('Fichier du logo').setInputFiles('public/mail-brand.png');
  await expect(card.getByRole('status')).toContainText('Logo enregistré.');
  await expect(card.getByRole('img', { name: 'Votre logo' })).toBeVisible();
  if (process.env['SHOTS']) await card.screenshot({ path: `${process.env['SHOTS']}/logo-${test.info().project.name}.png` });

  await page.goto(`/devices/${device}?tab=measures`);
  await page.getByRole('button', { name: 'Exporter', exact: true }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByRole('button', { name: 'Rapport PDF' }).click();
  // Un rapport choisit lui-même son détail.
  await expect(dialog.getByRole('button', { name: 'Une ligne par heure' })).toHaveCount(0);
  await shot(page, 'export-pdf');
  const downloading = page.waitForEvent('download');
  await dialog.getByRole('button', { name: 'Télécharger' }).click();
  const file = await downloading;
  expect(file.suggestedFilename()).toMatch(/\.pdf$/);
  if (process.env['SHOTS']) await file.saveAs(`${process.env['SHOTS']}/rapport-${test.info().project.name}.pdf`);

  await page.goto('/account');
  await card.getByRole('button', { name: 'Supprimer' }).click();
  await expect(card.getByRole('status')).toContainText('Logo supprimé.');
  await expect(card.getByRole('img')).toHaveCount(0);
});
