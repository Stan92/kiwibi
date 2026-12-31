import { Locator, Page, expect, test } from '@playwright/test';
import { choose, plugIn, signUp } from './kiwibi';

const shot = async (page: Page, name: string) => {
  if (!process.env['SHOTS']) return;
  await page.waitForTimeout(500);   // les couleurs changent en douceur
  await page.evaluate(() => scrollTo(0, 0));
  await page.screenshot({ path: `${process.env['SHOTS']}/${name}-${test.info().project.name}.png`, fullPage: true });
};

const pieceOf = (page: Page, name: string) => page.getByRole('button', { name: new RegExp(`^Pièce de ${name}\\s:`) });
/** Touche la pièce d'un appareil, puis une autre dans la fenêtre. */
const put = async (page: Page, piece: Locator, room: string) => {
  await piece.click();
  const dialog = page.getByRole('dialog');
  await dialog.getByRole('button', { name: room, exact: true }).click();
  await expect(dialog).toBeHidden();
};

test('ranger ses appareils par pièce, une ampoule ailleurs que sa passerelle', async ({ page }) => {
  test.slow();
  const account = await signUp(page);
  const place = await account.addPlace('Maison');
  const access = await account.addDevice('Passerelle', place.id);
  await account.addDevice('Capteur du salon', place.id);
  await account.addDevice('Vanne', place.id);
  const unplug = plugIn(access, '../tools/Kiwibi.Simulator/contrat-ampoules.json');
  try {
    // Sans pièce, la liste reste une simple liste.
    await page.goto('/devices');
    await expect(page.getByRole('link', { name: 'Capteur du salon' })).toBeVisible();
    await expect(page.getByLabel('Pièce', { exact: true })).toHaveCount(0);
    await expect(async () => {
      await page.goto('/devices/rooms');
      await expect(pieceOf(page, 'Ampoule cd12')).toBeVisible({ timeout: 3_000 });
    }).toPass({ timeout: 30_000 });
    await expect(page.getByText('Encore 5 sans affectation.')).toBeVisible();

    // La première pièce se crée d'un geste, et range aussitôt.
    const dialog = page.getByRole('dialog');
    const sensor = pieceOf(page, 'Capteur du salon');
    await sensor.click();
    const [name, add] = [dialog.getByLabel('Nom de la pièce'), dialog.getByRole('button', { name: 'Ajouter', exact: true })];
    await expect(add).toBeDisabled();
    // L'icône suit le nom ; choisie sans nom, elle propose le sien. Échap ne ferme que la grille.
    await name.fill('Garage');
    await dialog.getByRole('button', { name: 'Icône : Garage' }).click();
    await shot(page, 'piece-icones');
    await page.keyboard.press('Escape');
    await expect(dialog.getByRole('group', { name: 'Icône' })).toBeHidden();
    await expect(name).toHaveValue('Garage');
    await name.fill('');
    await dialog.getByRole('button', { name: 'Icône : Autre pièce' }).click();
    await dialog.getByRole('button', { name: 'Cuisine', exact: true }).click();
    await expect(name).toHaveValue('Cuisine');
    await dialog.getByRole('button', { name: 'Icône : Cuisine' }).click();
    await dialog.getByRole('button', { name: 'Salon', exact: true }).click();
    await expect(name).toHaveValue('Salon');
    await shot(page, 'piece-ajouter');
    await dialog.getByRole('button', { name: 'Ajouter', exact: true }).click();
    await expect(dialog).toBeHidden();
    await expect(sensor).toHaveText('Salon');
    // Les autres peuvent maintenant y aller, mais n'y sont pas.
    await expect(pieceOf(page, 'Vanne')).toHaveText('Sans affectation');
    await expect(page.getByText('Encore 4 sans affectation.')).toBeVisible();
    await shot(page, 'pieces-une');

    // Un nom à soi, puis un doublon refusé.
    const lamp = pieceOf(page, 'Ampoule cd12');
    await expect(lamp).toHaveText('Sans affectation');
    await lamp.click();
    await dialog.getByRole('button', { name: 'Fermer' }).click();
    await expect(dialog).toBeHidden();
    await expect(lamp).toHaveText('Sans affectation');
    await lamp.click();
    await shot(page, 'pieces-choisir');
    await name.fill('salon');
    await dialog.getByRole('button', { name: 'Ajouter', exact: true }).click();
    await expect(dialog.getByRole('alert')).toContainText('déjà une pièce de ce nom');
    await name.fill('Chambre de Zoé');
    await dialog.getByRole('button', { name: 'Ajouter', exact: true }).click();
    await expect(dialog).toBeHidden();
    await expect(lamp).toHaveText('Chambre de Zoé');

    // La passerelle n'entraîne pas ses ampoules : chacune a sa pièce, ou aucune.
    await put(page, pieceOf(page, 'Passerelle'), 'Salon');
    await expect(pieceOf(page, 'Salon')).toHaveText('Sans affectation');
    await expect(lamp).toHaveText('Chambre de Zoé');
    await expect(page.getByText('Encore 2 sans affectation.')).toBeVisible();
    await shot(page, 'pieces-ranger');
    // Le rond d'une ampoule commence là où commence le nom de sa carte.
    const left = (at: Locator) => at.evaluate((one) => Math.round(one.getBoundingClientRect().left));
    const line = (name: string) => page.getByRole('listitem').filter({ has: pieceOf(page, name) });
    expect(Math.abs(await left(line('Salon').locator('.kb-kind')) - await left(line('Passerelle').locator('strong')))).toBeLessThanOrEqual(1);

    // Le chevron cache les ampoules, dit ce qui reste à ranger, et s'en souvient.
    const fold = page.getByRole('button', { name: /^Passerelle\s: 2 objets/ });
    await expect(fold).toHaveAttribute('aria-expanded', 'true');
    await fold.click();
    await expect(lamp).toHaveCount(0);
    await expect(fold).toHaveText('2 objets, dont 1 sans affectation');
    await shot(page, 'pieces-replie');
    await page.reload();
    await expect(fold).toHaveAttribute('aria-expanded', 'false');
    await fold.click();
    await expect(lamp).toHaveText('Chambre de Zoé');

    // Une pièce s'enlève aussi.
    await put(page, sensor, 'Sans affectation');
    await expect(page.getByText('Encore 3 sans affectation.')).toBeVisible();
    await page.reload();
    await expect(sensor).toHaveText('Sans affectation');
    await put(page, sensor, 'Salon');
    await expect(page.getByText('Encore 2 sans affectation.')).toBeVisible();

    // La liste suit ; l'ampoule y a sa ligne, sous sa pièce.
    await page.getByRole('tab', { name: 'Liste' }).click();
    await expect(page).not.toHaveURL(/tab=/);
    await expect(page.locator('.kb-group')).toHaveText(['Chambre de Zoé', 'Salon', 'Sans affectation']);
    const bulb = page.getByRole('row').filter({ hasText: 'Ampoule cd12' });
    await expect(bulb).toContainText('Relié à Passerelle');
    await shot(page, 'pieces-liste');
    // Au même endroit que sa carte, une ampoule se lit sous elle.
    await account.putObjects(access.deviceId, (await account.addRoom('Bureau', place.id)).id);
    await page.goto('/devices/rooms');
    await put(page, pieceOf(page, 'Passerelle'), 'Bureau');
    await page.goto('/devices');
    await expect(page.locator('.kb-group')).toHaveText(['Bureau', 'Salon', 'Sans affectation']);
    await expect(page.locator('.kb-sub')).toHaveCount(2);
    await expect(bulb).not.toContainText('Relié à');
    await shot(page, 'pieces-sous-la-carte');
    const nested = page.getByRole('button', { name: 'Passerelle : 2 objets' });
    await nested.click();
    await expect(bulb).toHaveCount(0);
    await nested.click();
    await page.goto('/devices/rooms');
    await put(page, lamp, 'Chambre de Zoé');
    await page.goto('/devices');
    await page.getByLabel('Pièce', { exact: true }).selectOption({ label: 'Chambre de Zoé' });
    await expect(page).toHaveURL(/room=/);
    await expect(page.getByRole('link', { name: 'Capteur du salon' })).toHaveCount(0);
    await bulb.getByRole('link', { name: 'Ampoule cd12' }).click();
    await expect(page).toHaveURL(new RegExp(`/devices/${access.deviceId}\\?tab=orders`));
    await expect(page.locator('.kb-summary')).toContainText('Bureau, Maison');
  } finally {
    unplug();
  }
});

test('la pièce se choisit aussi dans la fiche, se renomme et se supprime sans rien emporter', async ({ page }) => {
  const account = await signUp(page);
  const place = await account.addPlace('Maison');
  await account.addPlace('Chalet');
  await account.addDevice('Vanne', place.id);
  await page.goto('/rooms');
  const dialog = page.getByRole('dialog');
  const rooms = page.getByRole('region', { name: 'Pièces de Maison' });
  await rooms.getByRole('button', { name: 'Ajouter une pièce' }).click();
  await dialog.getByLabel('Nom de la pièce').fill('Serre');
  await dialog.getByRole('button', { name: 'Ajouter', exact: true }).click();
  await expect(rooms).toContainText('Rien dedans');

  await page.goto('/devices');
  await choose(page.getByRole('row').filter({ hasText: 'Vanne' }), 'Modifier Vanne');
  await dialog.getByLabel('Pièce').selectOption({ label: 'Serre' });
  // Un autre lieu n'a pas cette pièce ; revenir au premier retrouve celle d'avant, aucune.
  await dialog.getByLabel('Lieu').selectOption({ label: 'Chalet' });
  await expect(dialog.getByLabel('Pièce')).toHaveCount(0);
  await dialog.getByLabel('Lieu').selectOption({ label: 'Maison' });
  await dialog.getByLabel('Pièce').selectOption({ label: 'Serre' });
  await dialog.getByRole('button', { name: 'Enregistrer' }).click();
  await expect(dialog).toBeHidden();
  await expect(page.locator('.kb-group')).toHaveText(['Serre · Maison']);
  // Les pièces proposées sont celles du lieu choisi ; pour tous les lieux, aucune.
  const [where, which] = [page.getByLabel('Lieu', { exact: true }), page.getByLabel('Pièce', { exact: true })];
  await expect(which.getByRole('option')).toHaveText(['Toutes les pièces']);
  await where.selectOption({ label: 'Maison' });
  await expect(which.getByRole('option')).toHaveText(['Toutes les pièces', 'Serre']);
  await which.selectOption({ label: 'Serre' });
  await expect(page).toHaveURL(/room=/);
  await where.selectOption({ label: 'Chalet' });
  await expect(which.getByRole('option')).toHaveText(['Toutes les pièces']);
  await expect(page).not.toHaveURL(/room=/);

  await page.goto('/rooms');
  const row = rooms.getByRole('listitem').filter({ hasText: 'Serre' });
  await expect(row).toContainText('1 appareil');
  await shot(page, 'pieces-gerer');
  await choose(row, 'Modifier Serre');
  await dialog.getByLabel('Nom de la pièce').fill('Véranda');
  await dialog.getByRole('button', { name: 'Enregistrer' }).click();
  await expect(dialog).toBeHidden();
  await choose(rooms.getByRole('listitem').filter({ hasText: 'Véranda' }), 'Supprimer Véranda');
  await expect(dialog).toContainText('reste dans Kiwibi, sans affectation');
  await dialog.getByRole('button', { name: 'Supprimer' }).click();
  await expect(dialog).toBeHidden();
  await expect(rooms).toContainText("Aucune pièce pour l'instant.");
  await page.goto('/devices');
  await expect(page.getByRole('link', { name: 'Vanne' })).toBeVisible();
  await expect(page.locator('.kb-group')).toHaveCount(0);
});
