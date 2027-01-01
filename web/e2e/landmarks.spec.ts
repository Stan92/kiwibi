import { Page, expect, test } from '@playwright/test';
import { choose, goTo, openMenu, openOrders, plugIn, setTime, signUp } from './kiwibi';

const shot = async (page: Page, name: string) => {
  if (!process.env['SHOTS']) return;
  await page.waitForTimeout(500);   // les couleurs changent en douceur
  await page.evaluate(() => scrollTo(0, 0));
  await page.screenshot({ path: `${process.env['SHOTS']}/${name}-${test.info().project.name}.png`, fullPage: true });
};

test('le menu tient en six pages, le reste est rangé sous « Gérer »', async ({ page }) => {
  const account = await signUp(page);
  await account.addPlace('Maison', { latitude: 48.85, longitude: 2.35 });
  await page.goto('/dashboard');
  await openMenu(page);
  const menu = page.getByRole('navigation', { name: 'Menu principal' });
  await expect(menu.getByRole('link')).toHaveText(['Accueil', 'Appareils', 'Automatismes', 'Alertes', 'Lieux et carte', 'Aide']);
  await shot(page, 'menu');
  await menu.getByRole('button', { name: 'Gérer' }).click();
  await expect(menu.getByRole('link', { name: 'Corbeille' })).toBeVisible();
  await shot(page, 'menu-gerer');

  // Ouvert par un lien, « Gérer » montre où l'on est.
  await menu.getByRole('button', { name: 'Gérer' }).click();
  await page.goto('/history');
  await openMenu(page);
  await expect(menu.getByRole('link', { name: 'Historique' })).toHaveAttribute('aria-current', 'page');

  // La liste et la carte sont la même entrée du menu.
  await page.goto('/places');
  await expect(page.getByRole('link', { name: 'Maison' })).toBeVisible();
  await shot(page, 'lieux');
  await page.getByRole('navigation', { name: 'Montrer les lieux' }).getByRole('link', { name: 'Carte' }).click();
  await expect(page).toHaveURL(/\/map$/);
  await openMenu(page);
  await expect(menu.getByRole('link', { name: 'Lieux et carte' })).toHaveAttribute('aria-current', 'page');
});

test('toucher une ligne l’ouvre, « … » montre le reste', async ({ page }) => {
  const account = await signUp(page);
  const place = await account.addPlace('Maison');
  await account.addDevice('Cave', place.id);
  await page.goto('/devices');
  const row = page.getByRole('row').filter({ hasText: 'Cave' });
  await expect(row).toBeVisible();
  await shot(page, 'appareils');
  await row.getByRole('button', { name: 'Autres actions pour Cave' }).click();
  await expect(page.getByRole('button', { name: 'Mettre Cave à la corbeille' })).toBeVisible();
  await shot(page, 'appareils-menu');
  await page.keyboard.press('Escape');

  // N'importe où sur la ligne, pas seulement sur le nom.
  const { width, height } = (await row.boundingBox())!;
  await row.click({ position: { x: width * .6, y: height - 6 } });
  await expect(page.getByRole('heading', { level: 1, name: 'Cave' })).toBeVisible();

  await goTo(page, 'Utilisateurs');
  await page.getByRole('row').filter({ hasText: 'Dominique Durand' }).waitFor();
  await shot(page, 'utilisateurs');
});

test('un réglage se programme et se garde en favori depuis son bouton « … » ; la partie technique est repliée', async ({ page }) => {
  test.slow();   // la carte se branche
  const account = await signUp(page);
  const lamp = await account.addDevice('Lampe', (await account.addPlace('Atelier')).id);
  const unplug = plugIn(lamp);
  try {
    await page.goto(`/devices/${lamp.deviceId}`);
    await expect(page.getByText('En ligne').first()).toBeVisible({ timeout: 15_000 });
    await openOrders(page);
    await expect(page.getByText(lamp.deviceId)).toBeHidden();
    await page.getByText('Informations techniques').click();
    await expect(page.getByText(lamp.deviceId)).toBeVisible();
    await shot(page, 'appareil');

    const setting = page.locator('.kb-setting-row', { hasText: 'Marche ou arrêt' });
    await setting.getByRole('button', { name: 'Autres actions pour Marche ou arrêt' }).click();
    await shot(page, 'reglage');
    await page.keyboard.press('Escape');
    await choose(setting, 'Programmer…');
    const dialog = page.getByRole('dialog', { name: 'Programmer une commande' });
    await expect(dialog.getByLabel('Commande')).toHaveText('Marche ou arrêt');
    await setTime(dialog.getByRole('group', { name: 'Heure' }), '23:58');
    await dialog.getByRole('button', { name: 'Programmer' }).click();
    await expect(dialog).toBeHidden();
    // Le message mène à la rubrique où la programmation se retrouve ; l'onglet dit combien il y en a.
    await page.getByRole('button', { name: 'Voir', exact: true }).click();
    await expect(page.getByRole('tab', { name: 'Automatismes 1' })).toHaveAttribute('aria-selected', 'true');
    await expect(page.getByRole('region', { name: 'À venir' })).toContainText('Marche ou arrêt');
    await expect(page.getByRole('region', { name: 'Scénarios' })).toContainText('Aucun scénario ne concerne cet appareil');
    await shot(page, 'appareil-automatismes');
  } finally {
    unplug();
  }
});

test('la taille du texte et le contraste se choisissent, et restent après un rechargement', async ({ page }) => {
  await signUp(page);
  await page.goto('/account');
  const display = page.getByRole('region', { name: 'Affichage' });
  await display.getByRole('button', { name: 'Grande', exact: true }).click();
  await display.getByRole('button', { name: 'Fort' }).click();
  await shot(page, 'affichage');
  await page.reload();
  await expect(display.getByRole('button', { name: 'Grande', exact: true })).toHaveAttribute('aria-pressed', 'true');
  await expect(page.locator('html')).toHaveAttribute('data-kb-contrast', 'strong');
  await display.getByRole('button', { name: 'Sombres' }).click();
  await shot(page, 'affichage-sombre');
});
