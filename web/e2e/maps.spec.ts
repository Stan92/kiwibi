import { expect, Locator, Page, test } from '@playwright/test';
import { choose, signUp } from './kiwibi';

const shot = (page: Page, name: string) => page.screenshot({ path: `${process.env['SHOTS'] ?? 'test-results'}/${name}-${test.info().project.name}.png` });

/** La carte prend tout l'écran, garde ses points, puis rend sa place. */
async function whole(page: Page, map: Locator, native: boolean, leave: 'bouton' | 'Échap') {
  const before = (await map.boundingBox())!;
  await map.getByRole('button', { name: 'Plein écran' }).click();
  const exit = map.getByRole('button', { name: 'Quitter le plein écran' });
  await expect(exit).toBeVisible();
  expect(await page.evaluate(() => !!document.fullscreenElement)).toBe(native);
  // Rien ne la recouvre, pas même la barre du haut ou la fenêtre qui la contient.
  await expect.poll(() => map.evaluate((alone) => {
    // Avec sa liste d'appareils, si elle en a une.
    const one = alone.closest('.kb-map-frame') ?? alone;
    const box = one.getBoundingClientRect();
    const corners = [[2, 2], [innerWidth - 2, 2], [2, innerHeight - 2], [innerWidth - 2, innerHeight - 2]];
    return box.width >= innerWidth && box.height >= innerHeight && corners.every(([x, y]) => one.contains(document.elementFromPoint(x, y)));
  })).toBe(true);
  await expect(map.locator('.kb-pin, .kb-cluster').first()).toBeInViewport();
  if (leave === 'bouton') await exit.click();
  else await page.keyboard.press('Escape');
  await expect(map.getByRole('button', { name: 'Plein écran', exact: true })).toBeVisible();
  await expect.poll(async () => Math.round((await map.boundingBox())!.height)).toBe(Math.round(before.height));
}

for (const native of [true, false]) {
  test(native ? 'chaque carte se met en plein écran' : "sur iPhone, où le navigateur refuse le plein écran, la carte couvre la page", async ({ page }) => {
    // Safari sur iPhone ne le donne qu'à une vidéo.
    if (!native) await page.addInitScript(() => { for (const name of ['requestFullscreen', 'webkitRequestFullscreen', 'webkitRequestFullScreen']) delete (Element.prototype as unknown as Record<string, unknown>)[name]; });
    const user = await signUp(page);
    const place = await user.addPlace('Maison', { latitude: 48.85, longitude: 2.35 });
    await user.addDevice('Lampe', place.id);
    await user.addDevice('Porte', place.id);

    await page.goto('/map');
    const map = page.locator('.kb-map');
    await expect(map.locator('.kb-cluster')).toHaveCount(1);
    await whole(page, map, native, 'bouton');

    // Dans une fenêtre, qui reste ouverte quand on quitte le plein écran.
    await page.goto('/places');
    await choose(page.getByRole('region', { name: 'Liste des lieux' }).getByRole('listitem'), /^Modifier/);
    const dialog = page.getByRole('dialog');
    await expect(dialog.locator('.kb-pin')).toBeVisible();
    await whole(page, dialog.locator('.kb-map'), native, native ? 'bouton' : 'Échap');
    await expect(dialog).toBeVisible();
    await dialog.getByRole('button', { name: 'Annuler' }).click();

    // Sur l'accueil : en plein écran, un doigt ou la molette suffisent, comme sur toute carte.
    await user.setHome([{ kind: 'map', size: 2 }]);
    await page.goto('/dashboard');
    const widget = page.getByRole('group', { name: /^La carte de mes lieux/ });
    await expect(widget.locator('.kb-cluster')).toHaveCount(1);
    await whole(page, widget.locator('.kb-map'), native, 'bouton');
    await widget.getByRole('button', { name: 'Plein écran' }).click();
    await shot(page, `carte-pleine-${native ? 'vraie' : 'page'}`);
    // Toucher un groupe l'éclate ; toucher un appareil ouvre sa bulle, et son nom mène à sa page en quittant le plein écran.
    await widget.locator('.kb-cluster').click();
    await expect(widget.locator('.kb-pin')).toHaveCount(2);
    await expect(page).toHaveURL(/\/dashboard$/);
    await widget.getByRole('button', { name: /^Lampe/ }).click();
    await shot(page, `carte-groupe-${native ? 'vraie' : 'page'}`);
    await widget.getByRole('link', { name: 'Lampe' }).click();
    await expect(page.getByRole('heading', { name: 'Lampe', level: 1 })).toBeVisible();
    expect(await page.evaluate(() => document.documentElement.classList.contains('kb-map-over') || !!document.fullscreenElement)).toBe(false);
  });
}
