import { Page, expect, test } from '@playwright/test';
import { choose, described, openOrders, plugIn, signUp } from './kiwibi';

async function shot(page: Page, name: string) {
  if (!process.env['SHOTS']) return;
  await page.waitForTimeout(500);
  await page.screenshot({ path: `${process.env['SHOTS']}/${name}-${test.info().project.name}.png`, fullPage: true });
}

test("garder un réglage sur l'accueil, et le commander de là", async ({ page }) => {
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
    const button = favorite.getByRole('switch', { name: 'Lampe : Marche ou arrêt' });
    await expect(button).toBeEnabled();
    const before = await button.isChecked();
    await button.click();
    await expect(page.getByText(`Lampe · ${before ? "à l'arrêt" : 'en marche'}`, { exact: true })).toBeVisible({ timeout: 15_000 });
    await expect(favorite).toContainText(before ? "À l'arrêt" : 'En marche');
    await shot(page, 'favoris');

    // Retiré des favoris, il quitte l'accueil.
    await page.goto(`/devices/${lamp.deviceId}`);
    await openOrders(page);
    await choose(setting, 'Retirer des favoris');
    await expect(page.getByText('« Marche ou arrêt » retiré des favoris')).toBeVisible();
    await page.goto('/dashboard');
    await expect(page.getByRole('listitem', { name: "Aujourd'hui" })).toBeVisible();
    await expect(favorite).toHaveCount(0);
  } finally {
    unplug();
  }
});

test("garder une ampoule sur l'accueil", async ({ page }) => {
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
