import { Page, expect, test } from '@playwright/test';
import { choose, described, openOrders, plugIn, signUp } from './kiwibi';

async function shot(page: Page, name: string) {
  if (!process.env['SHOTS']) return;
  await page.waitForTimeout(500);
  await page.screenshot({ path: `${process.env['SHOTS']}/${name}-${test.info().project.name}.png`, fullPage: true });
}

test('garder un réglage sur le tableau de bord, et le commander de là', async ({ page }) => {
  test.slow();   // la carte se branche, puis répond
  const account = await signUp(page);
  const lamp = await account.addDevice('Lampe', (await account.addPlace('Atelier')).id);
  const unplug = plugIn(lamp);
  try {
    await page.goto(`/devices/${lamp.deviceId}`);
    await expect(page.getByText('En ligne').first()).toBeVisible({ timeout: 15_000 });
    await openOrders(page);
    const setting = page.locator('.kb-setting-row', { hasText: 'Marche ou arrêt' });
    await choose(setting, 'Ajouter aux favoris');
    await expect(page.getByText('« Marche ou arrêt » ajouté aux favoris')).toBeVisible();
    await expect(setting.getByRole('img', { name: 'Dans vos favoris' })).toBeVisible();
    await shot(page, 'favori-page');

    await page.goto('/dashboard');
    const favorite = page.getByRole('listitem', { name: 'Lampe : Marche ou arrêt' });
    await expect(favorite).toContainText('Atelier');
    await favorite.getByRole('button', { name: 'Allumer', exact: true }).click();
    await expect(page.getByText('Lampe · Marche ou arrêt : Allumer', { exact: true })).toBeVisible({ timeout: 15_000 });
    await expect(favorite.getByRole('button', { name: 'Allumer', exact: true })).toHaveAttribute('aria-pressed', 'true', { timeout: 15_000 });
    await shot(page, 'favoris');

    await favorite.getByRole('button', { name: 'Retirer « Lampe : Marche ou arrêt » des favoris' }).click();
    await expect(page.getByRole('heading', { name: 'Favoris' })).toBeHidden();
  } finally {
    unplug();
  }
});

test('réorganiser ses favoris, et ouvrir un message dans une fenêtre', async ({ page }) => {
  test.slow();   // la carte se branche avant de pouvoir garder ses réglages
  const account = await signUp(page);
  const lamp = await account.addDevice('Lampe', (await account.addPlace('Atelier')).id);
  const unplug = plugIn(lamp);
  try {
    await page.goto(`/devices/${lamp.deviceId}`);
    await expect(page.getByText('En ligne').first()).toBeVisible({ timeout: 15_000 });
    for (const type of ['switch', 'notify', 'reboot']) await account.addFavorite(lamp.deviceId, type);

    await page.goto('/dashboard');
    const card = page.locator('kiwibi-favorites');
    const names = () => card.getByRole('listitem').evaluateAll((items) => items.map((i) => i.getAttribute('aria-label')?.replaceAll('\u00a0', ' ')));
    await expect.poll(names).toEqual(['Lampe : Marche ou arrêt', 'Lampe : Message', 'Lampe : Redémarrer']);
    await shot(page, 'favoris-normal');

    // Un message est trop haut pour une carte : il s'ouvre dans une fenêtre, qui se ferme une fois l'ordre parti.
    await card.getByRole('button', { name: 'Message…' }).click();
    const dialog = page.getByRole('dialog', { name: 'Lampe · Message' });
    await dialog.getByLabel('Message à afficher').fill('Bonjour');
    await dialog.getByRole('button', { name: 'Envoyer' }).click();
    await expect(dialog).toBeHidden();

    // Annuler remet l'ordre d'avant.
    await card.getByRole('button', { name: 'Réorganiser' }).click();
    await expect(card.getByRole('button', { name: 'Allumer', exact: true })).toBeHidden();   // cartes réduites : rien ne s'envoie
    await card.getByRole('button', { name: /^Déplacer «\sLampe\s: Redémarrer\s»/ }).press('ArrowLeft');
    await expect.poll(names).toEqual(['Lampe : Marche ou arrêt', 'Lampe : Redémarrer', 'Lampe : Message']);
    await expect(card.getByRole('button', { name: /^Déplacer «\sLampe\s: Redémarrer\s», place 2 sur 3/ })).toBeFocused();
    await shot(page, 'favoris-reorganiser');
    await card.getByRole('button', { name: 'Annuler' }).click();
    await expect.poll(names).toEqual(['Lampe : Marche ou arrêt', 'Lampe : Message', 'Lampe : Redémarrer']);

    // À la souris, par la poignée ; « Terminé » garde l'ordre, que le serveur rend ensuite.
    await card.getByRole('button', { name: 'Réorganiser' }).click();
    const grip = card.getByRole('button', { name: /^Déplacer «\sLampe\s: Redémarrer\s»/ });
    const target = card.getByRole('listitem', { name: 'Lampe : Marche ou arrêt' });
    const from = (await grip.boundingBox())!, to = (await target.boundingBox())!;
    await page.mouse.move(from.x + from.width / 2, from.y + from.height / 2);
    await page.mouse.down();
    await page.mouse.move(from.x + from.width / 2 + 5, from.y + from.height / 2 + 5, { steps: 3 });
    await page.mouse.move(to.x + to.width / 3, to.y + to.height / 3, { steps: 15 });
    await shot(page, 'favoris-glisser');
    await page.mouse.up();
    await expect.poll(names).toEqual(['Lampe : Redémarrer', 'Lampe : Marche ou arrêt', 'Lampe : Message']);
    await card.getByRole('button', { name: 'Terminé' }).click();
    await expect(card.getByRole('button', { name: 'Réorganiser' })).toBeVisible();
    await page.reload();
    await expect.poll(names).toEqual(['Lampe : Redémarrer', 'Lampe : Marche ou arrêt', 'Lampe : Message']);
  } finally {
    unplug();
  }
});

test('garder une ampoule sur le tableau de bord', async ({ page }) => {
  test.slow();   // chaque ordre attend la réponse de l'ampoule simulée
  const account = await signUp(page);
  const access = await account.addDevice('Home', (await account.addPlace('Maison')).id);
  const unplug = plugIn(access, '../tools/Kiwibi.Simulator/contrat-ampoules.json');
  try {
    await page.goto(`/devices/${access.deviceId}`);
    await described(page);
    await openOrders(page);
    const salon = page.getByRole('list', { name: 'Ampoules' }).getByRole('listitem').filter({ hasText: 'Salon' });
    await expect(salon).toContainText('Allumée · 80 %', { timeout: 15_000 });
    await salon.getByRole('button', { name: 'Autres actions : Salon' }).click();
    await page.getByRole('button', { name: 'Ajouter aux favoris' }).click();
    await expect(page.getByText('« Salon » ajouté aux favoris')).toBeVisible();

    await page.goto('/dashboard#favoris');   // le raccourci de l'icône
    const favorite = page.getByRole('listitem', { name: 'Salon' });
    await expect(favorite).toBeInViewport();
    await expect(favorite).toContainText('Allumée · 80 %');
    await favorite.getByRole('switch', { name: 'Allumée : Salon' }).uncheck();
    await expect(favorite).toContainText('Éteinte', { timeout: 15_000 });
    await expect(page.getByText('Home · Salon : éteinte', { exact: true })).toBeVisible({ timeout: 15_000 });
    await shot(page, 'favori-ampoule');
  } finally {
    unplug();
  }
});
