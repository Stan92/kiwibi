import { expect, Page, test } from '@playwright/test';
import { signUp } from './kiwibi';

const shot = (page: Page, name: string) => page.screenshot({ path: `${process.env['SHOTS'] ?? 'test-results'}/${name}-${test.info().project.name}.png` });

test('un appareil se cherche par son nom, et se montre sur la carte', async ({ page, isMobile }) => {
  const user = await signUp(page);
  const [shop, farm, attic] = [
    await user.addPlace('Boutique', { latitude: 48.85, longitude: 2.35 }), await user.addPlace('Serre', { latitude: 43.3, longitude: 5.4 }), await user.addPlace('Grenier'),
  ];
  await user.addDevice('Frigo des boissons', shop.id);
  await user.addDevice('Porte', shop.id);
  await user.addDevice('Arrosage', farm.id);
  await user.addDevice('Compteur électrique', attic.id);

  await page.goto('/map');
  const map = page.locator('.kb-map');
  await expect(map.locator('.kb-pin, .kb-cluster')).toHaveCount(2);
  const open = page.getByRole('button', { name: 'Chercher un appareil' });
  if (isMobile) await open.click();
  const list = page.getByRole('region', { name: 'Liste des appareils' });
  await expect(list.getByRole('button', { name: /hors ligne/i })).toHaveCount(4);
  await expect(list.getByRole('heading')).toHaveText(['Boutique', 'Serre', 'Sans position']);

  // Au survol, le groupe qui contient l'appareil est désigné, avec son nom, et la carte ne bouge pas.
  const ring = page.locator('.kb-map-name');
  if (!isMobile) {
    const view = () => map.locator('.leaflet-map-pane').evaluate((one) => getComputedStyle(one).transform);
    const before = await view();
    await list.getByRole('button', { name: /^Porte/ }).hover();
    await expect(ring).toHaveText('Porte');
    await shot(page, 'liste-survol');
    await page.waitForTimeout(600);
    expect(await view()).toBe(before);
    await map.hover({ position: { x: 20, y: 200 } });
    await expect(ring).toBeHidden();
  }

  // Ajouté ailleurs, un appareil arrive de lui-même.
  await user.addDevice('Alarme', shop.id);
  await expect(list.getByRole('button', { name: /^Alarme/ })).toBeVisible({ timeout: 15_000 });

  // La recherche ignore les accents et les majuscules, et lit aussi le lieu.
  const find = page.getByRole('searchbox', { name: 'Chercher un appareil' });
  await find.fill('ELECTRIQUE');
  await expect(list.getByRole('button', { name: /^Compteur électrique/ })).toBeVisible();
  await expect(list.getByRole('button', { name: /hors ligne/i })).toHaveCount(1);
  await find.fill('boutique fri');
  await expect(list.getByRole('button', { name: /hors ligne/i })).toHaveCount(1);
  await expect(map.locator('.kb-cluster')).toHaveClass(/hit/);
  await expect(map.locator('.kb-pin')).not.toHaveClass(/hit/);

  // Choisi : la carte s'approche, éclate le groupe et montre la bulle.
  await list.getByRole('button', { name: /^Frigo des boissons/ }).click();
  await expect(map.locator('.leaflet-popup').getByRole('link', { name: 'Frigo des boissons' })).toBeVisible();
  await expect(ring).toBeHidden();
  await expect(map.locator('.kb-pin')).toHaveCount(3);
  await shot(page, 'liste-choisi');
  await find.fill('introuvable');
  await expect(list).toContainText('Aucun appareil ne porte ce nom.');
  await find.fill('');

  // Hors du cadre : la carte glisse jusqu'à lui.
  if (!isMobile) {
    await list.getByRole('button', { name: /^Arrosage/ }).hover();
    await expect(ring).toHaveText('Arrosage');
    await expect(map.locator('.kb-pin[title^=Arrosage]')).toBeInViewport();
    // Au clavier aussi, d'une ligne à l'autre en sautant les titres.
    await list.getByRole('button', { name: /^Arrosage/ }).focus();
    await page.keyboard.press('ArrowUp');
    await expect(list.getByRole('button', { name: /^Porte/ })).toBeFocused();
  }

  // La liste reste en plein écran.
  await map.getByRole('button', { name: 'Plein écran' }).click();
  await expect(list).toBeInViewport();
  await expect.poll(() => page.locator('.kb-map-frame').evaluate((one) => one.getBoundingClientRect().height >= innerHeight)).toBe(true);
  await shot(page, 'liste-pleine');

  // Sans position : on lui en donne une, et la fenêtre se voit.
  await list.getByRole('button', { name: /^Compteur électrique/ }).click();
  const dialog = page.getByRole('dialog');
  await expect(dialog.getByRole('textbox', { name: 'Nom' })).toHaveValue('Compteur électrique');
  await dialog.getByRole('button', { name: 'Annuler' }).click();
  await expect(dialog).toBeHidden();

  await list.getByRole('button', { name: 'Replier la liste' }).click();
  await expect(list).toBeHidden();
  await expect(open).toBeVisible();
});
