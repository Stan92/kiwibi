import { expect, test } from '@playwright/test';
import { described, openOrders, plugIn, signUp } from './kiwibi';

test("remplacer une ampoule : l'autre prend sa place, son nom et son favori", async ({ page }, info) => {
  test.slow();   // chaque ordre attend la réponse de l'ampoule simulée
  const account = await signUp(page);
  const access = await account.addDevice('Home', (await account.addPlace('Maison')).id);
  const unplug = plugIn(access, '../tools/Kiwibi.Simulator/contrat-ampoules.json');
  try {
    await page.goto(`/devices/${access.deviceId}`);
    await described(page);
    await openOrders(page);
    const lamps = page.getByRole('list', { name: 'Ampoules' });
    const salon = lamps.getByRole('listitem').filter({ hasText: 'Salon' });
    await expect(salon).toContainText('Allumée', { timeout: 15_000 });
    // Dans l'autre sens, celle du salon répond : elle peut se montrer, puis revient comme avant.
    await lamps.getByRole('button', { name: 'Autres actions : Ampoule cd12' }).click();
    await page.getByRole('button', { name: 'Remplacer…' }).click();
    const other = page.getByRole('dialog', { name: /Remplacer « Ampoule cd12 »/ });
    await other.getByRole('button', { name: /Faire changer/ }).click();
    await expect(salon).toContainText('Éteinte');
    await expect(salon).toContainText('Allumée', { timeout: 15_000 });
    await expect(other.getByRole('button', { name: /Faire changer/ })).toBeEnabled();
    await other.getByRole('button', { name: 'Annuler' }).click();
    await expect(other).toBeHidden();

    await salon.getByRole('button', { name: 'Autres actions : Salon' }).click();
    // La fenêtre compte ce qui est déjà enregistré.
    const kept = page.waitForResponse((r) => r.url().includes('/api/favorites') && r.request().method() !== 'GET');
    await page.getByRole('button', { name: 'Ajouter aux favoris' }).click();
    await kept;

    await salon.getByRole('button', { name: 'Autres actions : Salon' }).click();
    await page.getByRole('button', { name: 'Remplacer…' }).click();
    const dialog = page.getByRole('dialog', { name: /Remplacer « Salon »/ });
    await expect(dialog.getByRole('button', { name: /Ampoule cd12/ })).toHaveAttribute('aria-pressed', 'true');
    await expect(dialog).toContainText('1 favori');
    // Injoignable : elle ne peut pas se montrer.
    await expect(dialog.getByRole('button', { name: /Faire changer/ })).toHaveCount(0);
    if (process.env['SHOTS']) {
      await page.waitForTimeout(500);
      await page.screenshot({ path: `${process.env['SHOTS']}/remplacer-ampoule-${info.project.name}.png` });
    }
    await dialog.getByRole('button', { name: 'Remplacer', exact: true }).click();
    await expect(dialog).toBeHidden();
    await expect(page.getByText(/«\sSalon\s»\s: remplacement fait/)).toBeVisible();
    // La carte a donné le nom de l'ancienne à la nouvelle.
    await expect(lamps.getByRole('listitem').filter({ hasText: 'Salon' })).toHaveCount(2, { timeout: 15_000 });
  } finally {
    unplug();
  }
});
