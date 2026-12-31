import { expect, test } from '@playwright/test';
import { plugIn, signUp } from './kiwibi';

test('une carte jamais connectée dit pourquoi, sur sa fiche et dans la liste', async ({ page }, info) => {
  const user = await signUp(page);
  const probe = await user.addDevice('Sonde', (await user.addPlace('Cave')).id);

  await page.goto('/devices');
  await expect(page.getByRole('row').filter({ hasText: 'Sonde' }).getByText('Jamais connectée').filter({ visible: true })).toBeVisible();

  await page.goto(`/devices/${probe.deviceId}`);
  const help = page.getByRole('region', { name: 'Pourquoi hors ligne ?' });
  await expect(help).toContainText('Jamais connectée');
  await expect(help.getByRole('listitem').first()).toContainText('alimentée');
  await help.getByText('Ce que Kiwibi sait').click();
  await expect(help).toContainText('Aucun message reçu de cette carte');
  if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/hors-ligne-${info.project.name}.png`, fullPage: true });

  // Le bouton ouvre la fenêtre d'une nouvelle clé.
  await help.getByRole('button', { name: 'Changer la clé' }).click();
  await expect(page.getByRole('dialog')).toBeVisible();
});

test("l'encadré d'une carte hors ligne reste en place quand la page se relit", async ({ page }) => {
  const account = await signUp(page);
  const place = await account.addPlace('Maison');
  const silent = await account.addDevice('Grenier', place.id);
  const talking = await account.addDevice('Salon', place.id);
  await page.goto(`/devices/${silent.deviceId}`);
  await expect(page.getByRole('region', { name: 'Pourquoi hors ligne ?' })).toBeVisible();
  // Chaque retrait de l'encadré fait remonter puis redescendre toute la page.
  await page.evaluate(() => {
    const seen = window as unknown as { removed: number };
    seen.removed = 0;
    new MutationObserver((all) => all.forEach((m) => (seen.removed += m.removedNodes.length)))
      .observe(document.querySelector('kiwibi-offline-help')!, { childList: true });
  });
  // Une autre carte qui parle suffit à faire relire la page.
  let read = 0;
  page.on('response', (r) => { if (r.url().endsWith(`/api/devices/${silent.deviceId}`)) read++; });
  const unplug = plugIn(talking);
  try {
    await expect.poll(() => read, { timeout: 25_000 }).toBeGreaterThan(3);
    expect(await page.evaluate(() => (window as unknown as { removed: number }).removed)).toBe(0);
  } finally {
    unplug();
  }
});
