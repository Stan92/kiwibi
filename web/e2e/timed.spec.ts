import { Page, expect, test } from '@playwright/test';
import { choose, described, openJournal, openOrders, plugIn, signUp } from './kiwibi';

async function shot(page: Page, name: string) {
  if (!process.env['SHOTS']) return;
  await page.waitForTimeout(500);
  await page.screenshot({ path: `${process.env['SHOTS']}/${name}-${test.info().project.name}.png`, fullPage: true });
}

test('allumer une lampe pour une durée, prolonger, puis arrêter', async ({ page }) => {
  test.slow();   // la carte se branche, puis répond à chaque ordre
  const account = await signUp(page);
  const lamp = await account.addDevice('Lampe', (await account.addPlace('Atelier')).id);
  const unplug = plugIn(lamp);
  try {
    await page.goto(`/devices/${lamp.deviceId}`);
    await expect(page.getByText('En ligne').first()).toBeVisible({ timeout: 15_000 });
    await openOrders(page);
    const [on, off] = [page.getByRole('button', { name: 'Allumer', exact: true }), page.getByRole('button', { name: 'Éteindre', exact: true })];
    await expect(off).toHaveAttribute('aria-pressed', 'true');

    const setting = page.locator('.kb-setting-row', { hasText: 'Marche ou arrêt' });
    await choose(setting, 'Pour une durée…');
    const dialog = page.getByRole('dialog', { name: 'Pour une durée' });
    await expect(dialog).toContainText('Kiwibi remettra « Éteindre »');
    await dialog.getByLabel('Pendant').selectOption({ label: '30 min' });
    await dialog.getByRole('button', { name: 'Envoyer' }).click();
    await expect(dialog).toBeHidden();

    const line = page.getByRole('status').filter({ hasText: 'jusqu' });
    await expect(line).toContainText(/\s: Allumer jusqu'à (\p{L}+ )?\d\d:\d\d, puis Éteindre/u);
    await expect(on).toHaveAttribute('aria-pressed', 'true', { timeout: 15_000 });
    await shot(page, 'duree');
    const before = await line.textContent();
    await page.getByRole('button', { name: /^Prolonger/ }).click();
    await page.getByRole('button', { name: '30 min de plus' }).click();
    await expect(line).not.toHaveText(before!);

    await page.getByRole('button', { name: 'Arrêter maintenant' }).click();
    await expect(line).toBeHidden({ timeout: 15_000 });
    await expect(off).toHaveAttribute('aria-pressed', 'true', { timeout: 15_000 });
    await setting.getByRole('button', { name: /^Autres actions/ }).click();
    await expect(page.getByRole('button', { name: 'Pour une durée…' })).toBeEnabled();
    await page.keyboard.press('Escape');

    await openJournal(page, 'Commandes envoyées');
    await expect(page.getByText('Pour 30 min')).toBeVisible();
  } finally {
    unplug();
  }
});

test("une ampoule pour une durée, et son menu ouvert sous ses trois points", async ({ page }) => {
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

    const menu = salon.getByRole('button', { name: 'Autres actions : Salon' });
    await menu.click();
    await expect(page.getByRole('button', { name: 'Renommer' })).toBeVisible();
    const first = page.getByRole('button', { name: 'Pour une durée…' });
    const [button, item] = [await menu.boundingBox(), await first.boundingBox()];
    expect(item!.y - (button!.y + button!.height)).toBeLessThan(40);
    await shot(page, 'menu-ampoule');
    await first.click();
    const dialog = page.getByRole('dialog', { name: 'Salon : pour une durée' });
    await dialog.getByLabel('Réglage').selectOption({ label: 'Luminosité' });
    await dialog.getByLabel('Pendant').selectOption({ label: '15 min' });
    // Rien ne changerait : refusé, la fenêtre le dit.
    await dialog.getByRole('button', { name: 'Envoyer' }).click();
    await expect(dialog).toContainText('déjà cette valeur');
    await dialog.getByRole('spinbutton').fill('20');
    await dialog.getByRole('button', { name: 'Envoyer' }).click();
    await expect(dialog).toBeHidden();
    await expect(salon.getByRole('status').filter({ hasText: 'jusqu' })).toContainText(/Salon\s: 20 % jusqu'à (\p{L}+ )?\d\d:\d\d, puis 80 %/u);
    await expect(salon).toContainText('Allumée · 20 %', { timeout: 15_000 });
    await shot(page, 'ampoule-duree');
    await salon.getByRole('button', { name: 'Arrêter maintenant' }).click();
    await expect(salon.getByRole('status').filter({ hasText: 'jusqu' })).toBeHidden({ timeout: 15_000 });
    await expect(salon).toContainText('Allumée · 80 %', { timeout: 15_000 });
  } finally {
    unplug();
  }
});
