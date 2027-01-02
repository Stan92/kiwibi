import { Page, expect, test } from '@playwright/test';
import { openJournal, plugIn, signUp } from './kiwibi';

async function shot(page: Page, name: string) {
  if (!process.env['SHOTS']) return;
  await page.waitForTimeout(600);
  await page.screenshot({ path: `${process.env['SHOTS']}/${name}-${test.info().project.name}.png`, fullPage: true });
}

test('une carte qui tombe entre au journal des pannes, puis en sort avec sa durée', async ({ page, browser }) => {
  test.slow();
  const user = await signUp(page);
  const cellar = await user.addPlace('Cave');
  const probe = await user.addDevice('Sonde', cellar.id);
  const wall = await user.addWall('Atelier', [cellar.id], { widgets: [{ kind: 'clock', size: 2 }, { kind: 'faults', size: 2, placeId: cellar.id }] });

  await page.goto('/problems');
  await expect(page.getByRole('heading', { name: 'Journal des pannes', level: 1 })).toBeVisible();
  const now = page.getByRole('region', { name: 'En ce moment' });
  const before = page.getByRole('region', { name: 'Terminées' });
  await expect(now).toContainText('Tout le matériel fonctionne.');
  await expect(before).toContainText('Aucune panne terminée.');

  // Elle se connecte, puis disparaît sans prévenir.
  await page.goto(`/devices/${probe.deviceId}`);
  let unplug = plugIn(probe);
  try {
    await expect(page.getByText('En ligne', { exact: true }).filter({ visible: true }).first()).toBeVisible({ timeout: 30_000 });
    unplug();
    await page.goto('/problems');
    await expect(now.getByRole('link', { name: 'Sonde' })).toBeVisible({ timeout: 90_000 });
    await expect(now).toContainText('Cave');
    await expect(now).toContainText('depuis');
    await shot(page, 'pannes-en-cours');

    // L'écran mural de l'atelier le montre aussi.
    const tablet = await browser.newContext();
    const screen = await tablet.newPage();
    await screen.goto(wall.address);
    await expect(screen.getByRole('region', { name: 'Matériel en défaut' })).toContainText('Sonde', { timeout: 20_000 });
    await shot(screen, 'pannes-mural');
    await tablet.close();

    // Ajouté à l'accueil, à la main.
    await page.goto('/dashboard');
    await page.getByRole('button', { name: 'Personnaliser' }).click();
    await page.getByRole('button', { name: /^Choisir les widgets/ }).click();
    const chooser = page.getByRole('dialog', { name: 'Choisir les widgets' });
    await chooser.getByRole('checkbox', { name: /Matériel en défaut/ }).check();
    await chooser.getByRole('button', { name: "C'est bon" }).click();
    await expect(chooser).toBeHidden();
    await page.getByRole('button', { name: 'Terminé' }).click();
    const tile = page.locator('kiwibi-faults-widget');
    await expect(tile).toContainText('Sonde');
    await expect(tile.getByRole('link', { name: 'Journal des pannes' })).toHaveAttribute('href', '/problems');
    await shot(page, 'pannes-accueil');

    unplug = plugIn(probe);
    await page.goto('/problems');
    await expect(before.getByRole('link', { name: 'Sonde' })).toBeVisible({ timeout: 60_000 });
    await expect(now).toContainText('Tout le matériel fonctionne.');
  } finally {
    unplug();
  }

  // Les filtres, puis le fichier.
  await before.getByLabel('Sorte de panne').selectOption({ label: 'Batterie presque vide' });
  await expect(before).toContainText('Aucune panne ne correspond à ces filtres.');
  await before.getByLabel('Sorte de panne').selectOption({ label: 'Hors ligne' });
  await expect(before.getByRole('link', { name: 'Sonde' })).toBeVisible();
  await shot(page, 'pannes-finies');
  await before.getByRole('button', { name: 'Exporter' }).click();
  const dialog = page.getByRole('dialog', { name: 'Exporter le journal des pannes' });
  const file = page.waitForEvent('download');
  await dialog.getByRole('button', { name: 'Télécharger' }).click();
  expect((await file).suggestedFilename()).toMatch(/\.xlsx$/);
  await expect(dialog).toBeHidden();

  // Sur sa fiche, seulement les siennes, sans répéter son nom.
  await page.goto(`/devices/${probe.deviceId}`);
  await openJournal(page, 'Pannes');
  await expect(page.locator('kiwibi-fault-log')).toContainText('Cet appareil fonctionne.');
  await expect(page.locator('kiwibi-fault-log').getByRole('listitem').first()).toContainText('Hors ligne');
  await shot(page, 'pannes-fiche');
});
