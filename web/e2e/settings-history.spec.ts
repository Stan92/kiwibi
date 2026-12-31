import { expect, test } from '@playwright/test';
import { goTo, openJournal, signUp } from './kiwibi';

test("l'historique dit qui a mis un appareil à la corbeille, et se filtre par sujet", async ({ page }, info) => {
  const user = await signUp(page);
  const lamp = await user.addDevice('Lampe', (await user.addPlace('Salon')).id);
  await page.goto(`/devices/${lamp.deviceId}`);
  await page.getByRole('button', { name: 'Autres actions', exact: true }).click();
  await page.getByRole('button', { name: 'Mettre à la corbeille', exact: true }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Mettre à la corbeille' }).click();
  await expect(page).toHaveURL('/devices');

  await goTo(page, 'Historique');
  const history = page.getByRole('region', { name: 'Historique des réglages' });
  const trashed = history.getByRole('row').filter({ hasText: 'Mise à la corbeille · Appareil' });
  await expect(trashed).toContainText('Lampe');
  await expect(trashed).toContainText('Dominique Durand');
  await expect(history.getByRole('row').filter({ hasText: 'Création · Lieu' })).toContainText('Nom : Salon');
  if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/historique-${info.project.name}.png`, fullPage: true });

  // Seulement les lieux : l'appareil disparaît de la liste.
  await page.getByLabel('Sujet').selectOption({ label: 'Lieux' });
  await expect(history.getByRole('row').filter({ hasText: 'Création · Lieu' })).toBeVisible();
  await expect(history.getByRole('row').filter({ hasText: 'Appareil' })).toHaveCount(0);
});

test("le journal d'un appareil montre ses réglages changés", async ({ page }) => {
  const user = await signUp(page);
  const lamp = await user.addDevice('Lampe', (await user.addPlace('Salon')).id);
  await page.goto(`/devices/${lamp.deviceId}`);
  await openJournal(page, 'Réglages');
  const settings = page.locator('.kb-history .tab-pane.active');
  await expect(settings.getByRole('row').filter({ hasText: 'Création' })).toContainText('Lieu : Salon');
  await expect(settings.getByRole('row').filter({ hasText: 'Création' })).toContainText('Dominique Durand');
});
