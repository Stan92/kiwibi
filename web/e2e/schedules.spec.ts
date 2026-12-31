import { expect, test } from '@playwright/test';
import { addKey, choose, openTab, plugIn, setTime, signUp, timeOf } from './kiwibi';

test('programmer une commande, la modifier, la suspendre puis la supprimer', async ({ page }, info) => {
  const user = await signUp(page);
  const lamp = await user.addDevice('Lampe', (await user.addPlace('Salon')).id);
  const unplug = plugIn(lamp);
  try {
    await page.goto(`/devices/${lamp.deviceId}`);
    await openTab(page, 'Automatismes');
    const card = page.getByRole('region', { name: 'Commandes programmées' });
    await expect(card.getByText(/Rien de programmé/)).toBeVisible();

    await card.getByRole('button', { name: 'Programmer' }).click();
    const dialog = page.getByRole('dialog');
    // Ce qui ne se programme pas n'est pas proposé.
    await expect(dialog.getByLabel('Commande').locator('option', { hasText: /dessin/i })).toHaveCount(0);
    await dialog.getByLabel('Commande').selectOption('switch');
    await setTime(dialog.getByRole('group', { name: 'Heure' }), '22:00');
    if (process.env['SHOTS']) await page.waitForTimeout(500);
    if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/programmer-${info.project.name}.png` });
    await dialog.getByRole('button', { name: 'Programmer' }).click();
    await expect(dialog).toBeHidden();
    const row = card.getByRole('row').filter({ hasText: 'Tous les jours à 22:00' });
    await expect(row).toContainText('par Dominique Durand');
    await expect(row).toContainText(/22:00/);
    expect(await page.evaluate(() => document.documentElement.scrollWidth - innerWidth)).toBeLessThanOrEqual(0);
    if (process.env['SHOTS']) await card.screenshot({ path: `${process.env['SHOTS']}/programmees-${info.project.name}.png` });

    await choose(card, /^Modifier /);
    await expect.poll(() => timeOf(dialog.getByRole('group', { name: 'Heure' }))).toBe('22:00');
    for (const day of ['sam', 'dim']) await dialog.getByRole('button', { name: day }).click();
    await dialog.getByRole('button', { name: 'Enregistrer' }).click();
    await expect(dialog).toBeHidden();
    await expect(card.getByText('lun, mar, mer, jeu, ven à 22:00')).toBeVisible();

    await choose(card, /^Suspendre /);
    await expect(card.getByText('Suspendue')).toBeVisible();
    await choose(card, /^Reprendre /);
    await expect(card.getByText('Suspendue')).toBeHidden();

    // Une date passée est refusée, et la fenêtre reste ouverte.
    await card.getByRole('button', { name: 'Programmer' }).click();
    await dialog.getByLabel('Commande').selectOption('switch');
    await dialog.getByRole('button', { name: 'Une seule fois' }).click();
    await dialog.getByLabel('Jour', { exact: true }).fill('01/01/2020');
    await dialog.getByLabel('Jour', { exact: true }).press('Enter');
    await setTime(dialog.getByRole('group', { name: 'Heure' }), '07:00');
    await dialog.getByRole('button', { name: 'Programmer' }).click();
    await expect(dialog.getByText('Cette date est passée.')).toBeVisible();
    await dialog.getByRole('button', { name: 'Annuler' }).click();
    await expect(dialog).toBeHidden();

    await choose(card, /^Mettre .* à la corbeille$/);
    await dialog.getByRole('button', { name: 'Mettre à la corbeille' }).click();
    await expect(dialog).toBeHidden();
    await expect(card.getByText(/Rien de programmé/)).toBeVisible();
  } finally {
    unplug();
  }
});

test("programmer une commande en le demandant à l'assistant", async ({ page }, info) => {
  const user = await signUp(page);
  const lamp = await user.addDevice('Lampe', (await user.addPlace('Salon')).id);
  const unplug = plugIn(lamp);
  try {
    await page.goto('/devices');
    await addKey(page, 'sk-essai-valide-0123456789wxyz');
    await page.goto(`/devices/${lamp.deviceId}`);
    await openTab(page, 'Automatismes');
    const list = page.getByRole('region', { name: 'Commandes programmées' });
    await expect(list.getByText(/Rien de programmé/)).toBeVisible();

    await page.getByRole('button', { name: 'Assistant', exact: true }).click();
    const panel = page.getByRole('region', { name: 'Assistant' });
    await panel.getByRole('button', { name: "J'ai compris" }).click();
    const field = panel.getByLabel('Votre question');
    await field.fill('Programme la lampe tous les soirs à 22 h');
    await field.press('Enter');
    const sheet = panel.getByRole('group', { name: /^Commande à programmer/ });
    await expect(sheet.getByText('Tous les jours à 22:00')).toBeVisible({ timeout: 15_000 });
    await expect(sheet.getByText(/Prochaines fois/)).toContainText(/(22:00.*){3}/);
    if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/fiche-programmer-${info.project.name}.png` });
    await sheet.getByRole('button', { name: 'Programmer' }).click();
    await expect(sheet.getByText('Commande programmée.')).toBeVisible();
    // La page dessous se met à jour d'elle-même.
    await expect(list.getByText('Tous les jours à 22:00')).toBeAttached({ timeout: 15_000 });
  } finally {
    unplug();
  }
});

test('programmer une commande au coucher du soleil', async ({ page }, info) => {
  const user = await signUp(page);
  const lamp = await user.addDevice('Lampe', (await user.addPlace('Salon', { latitude: 48.85, longitude: 2.35 })).id);
  const unplug = plugIn(lamp);
  try {
    await page.goto(`/devices/${lamp.deviceId}`);
    await openTab(page, 'Automatismes');
    const card = page.getByRole('region', { name: 'Commandes programmées' });
    await card.getByRole('button', { name: 'Programmer' }).click();
    const dialog = page.getByRole('dialog');
    await dialog.getByLabel('Commande').selectOption('switch');
    await dialog.getByRole('button', { name: 'Au coucher du soleil' }).click();
    await expect(dialog.getByRole('group', { name: 'Heure' })).toBeHidden();
    await dialog.getByLabel('Décalage').selectOption('15 minutes avant');
    const note = dialog.getByText(/Prochaines fois\s:/);
    // Trois jours de suite, chacun avec son heure.
    await expect(note).toHaveText(/(\p{L}+ \d\d:\d\d, ){2}\p{L}+ \d\d:\d\d\./u);
    if (process.env['SHOTS']) await page.waitForTimeout(500);
    if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/programmer-soleil-${info.project.name}.png` });
    expect(await page.evaluate(() => document.documentElement.scrollWidth - innerWidth)).toBeLessThanOrEqual(0);
    await dialog.getByRole('button', { name: 'Programmer' }).click();
    await expect(dialog).toBeHidden();
    const row = card.getByRole('row').filter({ hasText: 'Tous les jours, 15 minutes avant le coucher du soleil' });
    await expect(row).toBeVisible();

    await choose(card, /^Modifier /);
    await expect(dialog.getByRole('button', { name: 'Au coucher du soleil' })).toHaveAttribute('aria-pressed', 'true');
    await expect(dialog.getByLabel('Décalage')).toHaveValue('-15');
    await dialog.getByRole('button', { name: 'À une heure' }).click();
    await setTime(dialog.getByRole('group', { name: 'Heure' }), '21:00');
    await dialog.getByRole('button', { name: 'Enregistrer' }).click();
    await expect(dialog).toBeHidden();
    await expect(card.getByText('Tous les jours à 21:00')).toBeVisible();
  } finally {
    unplug();
  }
});

test("programmer une commande depuis « Automatismes », en choisissant l'appareil", async ({ page }, info) => {
  test.slow();   // les cartes se branchent
  const user = await signUp(page);
  const place = (await user.addPlace('Maison')).id;
  const [lamp, fan] = [await user.addDevice('Lampe', place), await user.addDevice('Ventilateur', place)];
  // Sans appareil relié, rien à programmer : l'écran le dit.
  await page.goto('/automations?tab=schedules');
  await expect(page.getByRole('button', { name: 'Programmer une commande' })).toBeHidden();
  await expect(page.getByText("Aucun de vos appareils n'a de commande à programmer.")).toBeVisible();
  const unplug = [plugIn(lamp), plugIn(fan)];
  try {
    const dialog = page.getByRole('dialog');
    await expect(async () => {
      await page.goto('/automations?tab=schedules');
      await page.getByRole('button', { name: 'Programmer une commande' }).click({ timeout: 2_000 });
      try {
        await dialog.getByLabel('Appareil', { exact: true }).selectOption({ label: 'Ventilateur (Maison)' }, { timeout: 2_000 });
      } catch (e) {
        await page.reload();
        throw e;
      }
    }).toPass({ timeout: 30_000 });
    if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/creer-heure-${info.project.name}.png` });
    await dialog.getByLabel('Commande').selectOption('switch');
    await dialog.getByLabel('État').selectOption({ label: 'Allumer' });
    await setTime(dialog.getByRole('group', { name: 'Heure' }), '07:30');
    await dialog.getByRole('button', { name: 'Programmer' }).click();
    await expect(dialog).toBeHidden();
    await expect(page.getByRole('listitem').filter({ hasText: 'Ventilateur' })).toContainText('Tous les jours à 07:30');
  } finally {
    unplug.forEach((stop) => stop());
  }
});
