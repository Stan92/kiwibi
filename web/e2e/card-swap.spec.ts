import { expect, test } from '@playwright/test';
import { described, plugIn, signUp } from './kiwibi';

test('remplacer une carte en panne : tout est gardé, et Kiwibi dit ce qui manque', async ({ page }, info) => {
  test.slow();   // deux cartes se branchent l'une après l'autre
  const shot = async (name: string) => {
    if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/${name}-${info.project.name}.png`, fullPage: true });
  };
  const account = await signUp(page);
  const lamp = await account.addDevice('Lampe', (await account.addPlace('Bureau')).id);
  let unplug = plugIn(lamp, '../tools/Kiwibi.Simulator/contrat-exemple.json');
  try {
    await page.goto(`/devices/${lamp.deviceId}`);
    await described(page);
    await account.addFavorite(lamp.deviceId, 'glow_level');
    await account.addFavorite(lamp.deviceId, 'switch');

    await page.getByRole('button', { name: 'Autres actions', exact: true }).first().click();
    await page.getByRole('button', { name: 'Remplacer la carte' }).click();
    const before = page.getByRole('dialog', { name: 'Remplacer la carte' });
    await expect(before).toContainText('2 favoris');
    await expect(before).toContainText("L'ancienne carte ne pourra plus se connecter");
    await shot('remplacer-avant');
    const answer = page.waitForResponse((r) => r.request().method() === 'POST' && r.url().endsWith('/replacement'));
    await before.getByRole('button', { name: 'Continuer' }).click();
    const key = await (await answer).json();
    unplug();
    const code = page.getByRole('dialog', { name: "Clé de l'appareil" });
    await code.getByRole('button', { name: "J'ai copié" }).click();
    await expect(code).toBeHidden();

    const swap = page.getByRole('region', { name: 'Carte remplacée' });
    await expect(swap).toContainText('Kiwibi attend la nouvelle carte');
    await shot('remplacer-attente');

    // Une carte d'un autre modèle : elle ne connaît pas la luminosité.
    unplug = plugIn(key, '../tools/Kiwibi.Simulator/contrat-portes.json');
    await expect(swap).toContainText('La nouvelle carte ne sait pas tout faire', { timeout: 20_000 });
    await expect(swap.getByRole('listitem').filter({ hasText: 'Un favori' })).toHaveCount(1);
    await expect(swap.getByRole('link', { name: /Un favori/ })).toHaveAttribute('href', '/dashboard');
    await shot('remplacer-resultat');

    // Refermé, il ne revient pas.
    await swap.getByRole('button', { name: /J'ai compris|Garder ainsi/ }).click();
    await expect(swap).toBeHidden();
    await page.reload();
    await expect(page.getByText('En ligne').first()).toBeVisible();
    await expect(swap).toBeHidden();
  } finally {
    unplug();
  }
});
