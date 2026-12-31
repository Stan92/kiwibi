import { execFileSync } from 'node:child_process';
import { Page, expect, test } from '@playwright/test';
import { plugIn, signUp } from './kiwibi';

const shot = async (page: Page, name: string) => {
  if (!process.env['SHOTS']) return;
  await page.waitForTimeout(500);
  await page.evaluate(() => scrollTo(0, 0));
  await page.screenshot({ path: `${process.env['SHOTS']}/${name}-${test.info().project.name}.png`, fullPage: true });
};

const sql = (text: string) => execFileSync('docker', ['exec', 'kiwibi-postgres', 'psql', '-U', 'kiwibi', '-d', 'kiwibi_e2e', '-c', text]);

/** Comme si cet appareil s'était tu il y a trois heures. */
const silence = (device: string) => sql(
  `UPDATE "Devices" SET "Online" = false, "FirstSeenAt" = now() - interval '9 days', "LastSeenAt" = now() - interval '3 hours' WHERE "Id" = '${device}'`);

/** Comme si une porte en ligne s'était ouverte il y a deux heures et demie. */
const open = (device: string) => sql(`
  UPDATE "Devices" SET "Online" = true, "Category" = 'contact', "FirstSeenAt" = now(), "LastSeenAt" = now() WHERE "Id" = '${device}';
  INSERT INTO "Events" ("Id", "AccountId", "DeviceId", "Type", "Signal", "Data", "At")
  SELECT gen_random_uuid(), "AccountId", "Id", 'Reported', 'motion', '{}', now() - interval '150 minutes' FROM "Devices" WHERE "Id" = '${device}'`);

test("l'accueil dit ce qui est à regarder, et commande les lampes pièce par pièce", async ({ page }) => {
  test.slow();
  const account = await signUp(page);
  const place = await account.addPlace('Maison');
  const gateway = await account.addDevice('Passerelle', place.id);
  const garage = await account.addDevice('Garage', place.id);
  const door = await account.addDevice('Porte', place.id);
  const unplug = plugIn(gateway, '../tools/Kiwibi.Simulator/contrat-ampoules.json');
  try {
    silence(garage.deviceId);
    open(door.deviceId);
    await page.goto('/dashboard');
    const watch = page.getByRole('region', { name: '1 chose à regarder' });
    await expect(watch).toContainText('« Garage » ne répond plus');

    // Sans pièce : une carte par lieu, et une invitation que l'on peut remettre.
    const home = page.getByRole('region', { name: 'Maison', exact: true });
    const lamp = home.getByRole('switch', { name: 'Salon : marche ou arrêt' });
    await expect(lamp).toBeEnabled({ timeout: 30_000 });
    // Une ampoule éteinte à son interrupteur mural ne se commande pas.
    await expect(home.getByRole('switch', { name: 'Ampoule cd12 : marche ou arrêt' })).toBeDisabled();
    await expect(page.getByText('Rangez vos appareils par pièce')).toBeVisible();
    await shot(page, 'accueil-sans-piece');
    await page.getByRole('button', { name: 'Plus tard' }).click();
    await expect(page.getByText('Rangez vos appareils par pièce')).toHaveCount(0);

    // L'interrupteur bouge tout de suite ; la carte confirme.
    const before = await lamp.isChecked();
    await lamp.click();
    await expect(lamp).toBeChecked({ checked: !before });
    await expect(page.getByText(`Salon · ${before ? "à l'arrêt" : 'en marche'}`)).toBeVisible({ timeout: 20_000 });
    await page.reload();
    await expect(lamp).toBeChecked({ checked: !before });

    // Une porte ne se commande pas : elle dit la dernière chose annoncée.
    await expect(home.locator('.kb-room-thing').filter({ hasText: 'Porte' })).toContainText('Mouvement · il y a 2 h');

    // Toutes les lumières d'un geste, puis plus rien à éteindre.
    if (before) await lamp.click();
    await expect(lamp).toBeChecked();
    const off = home.getByRole('button', { name: 'Maison : éteindre les lumières' });
    await expect(off).toBeEnabled({ timeout: 20_000 });
    await shot(page, 'accueil-lumieres');
    await off.click();
    await expect(page.getByText('Maison : lumières éteintes')).toBeVisible({ timeout: 20_000 });
    await expect(lamp).not.toBeChecked();
    await expect(off).toBeDisabled();

    // « Pourquoi ? » mène à l'appareil ; éteint exprès, il ne se signale plus.
    await watch.getByRole('button', { name: "« Garage » ne répond plus : C'est voulu" }).click();
    await expect(page.getByRole('region', { name: 'Tout va bien' })).toContainText('2 appareils répondent. Aucune alerte.');

    // Rangée, l'ampoule passe dans sa pièce ; le titre ouvre les appareils de la pièce.
    await page.goto('/devices/rooms');
    await page.getByRole('button', { name: /^Pièce de Salon\s:/ }).click();
    const dialog = page.getByRole('dialog');
    await dialog.getByLabel('Nom de la pièce').fill('Chambre');
    await dialog.getByRole('button', { name: 'Ajouter', exact: true }).click();
    await expect(dialog).toBeHidden();
    await page.goto('/dashboard');
    const bedroom = page.getByRole('region', { name: 'Chambre', exact: true });
    await expect(bedroom.getByRole('switch', { name: 'Salon : marche ou arrêt' })).toBeEnabled();
    await expect(page.getByRole('region', { name: 'Sans affectation' })).toContainText('1 autre appareil');

    // Ce qui s'est passé aujourd'hui : replié, avec le dernier événement.
    const today = page.getByRole('button', { name: /Ce qui s'est passé aujourd'hui/ });
    await expect(today).toContainText('Dernier : ');
    await today.click();
    await expect(page.getByRole('link', { name: /en 24 heures/ })).toHaveAttribute('href', '/problems');
    await shot(page, 'accueil-pieces');
    await bedroom.getByRole('link', { name: /Chambre/ }).first().click();
    await expect(page).toHaveURL(/\/devices\?room=/);
  } finally {
    unplug();
  }
});
