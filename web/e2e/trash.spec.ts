import { expect, Page, test } from '@playwright/test';
import { goTo, password, signUp } from './kiwibi';

async function putInTrash(page: Page, deviceId: string) {
  await page.goto(`/devices/${deviceId}`);
  await page.getByRole('button', { name: 'Autres actions', exact: true }).click();
  await page.getByRole('button', { name: 'Mettre à la corbeille', exact: true }).click();
  const dialog = page.getByRole('dialog');
  await expect(dialog).toContainText('sans nouvelle clé');
  await dialog.getByRole('button', { name: 'Mettre à la corbeille' }).click();
  await expect(page).toHaveURL('/devices');
}

test('un appareil mis à la corbeille revient par « Annuler » ou par la corbeille, puis s’efface pour de bon', async ({ page }, info) => {
  const user = await signUp(page);
  const lamp = await user.addDevice('Lampe', (await user.addPlace('Salon')).id);
  const list = page.getByRole('main');

  // Le message bref propose de revenir en arrière.
  await putInTrash(page, lamp.deviceId);
  await expect(page.getByText("Aucun appareil pour l'instant.")).toBeVisible();
  await page.getByRole('status').filter({ hasText: '« Lampe » est à la corbeille.' }).getByRole('button', { name: 'Annuler' }).click();
  await expect(page.getByRole('status').filter({ hasText: '« Lampe » est restauré.' })).toBeVisible();
  await expect(list.getByText('Lampe', { exact: true }).first()).toBeVisible();

  // La corbeille le garde, et le rend.
  await putInTrash(page, lamp.deviceId);
  await goTo(page, 'Corbeille');
  const trash = page.getByRole('region', { name: 'Corbeille' });
  const row = trash.getByRole('row').filter({ hasText: 'Lampe' });
  await expect(row).toContainText('Appareil · Salon');
  await expect(row).toContainText('par Dominique Durand');
  await expect(row).toContainText('Effacé dans 30 jours');
  if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/corbeille-${info.project.name}.png`, fullPage: true });
  await row.getByRole('button', { name: 'Restaurer Lampe' }).click();
  await expect(trash.getByText('La corbeille est vide.')).toBeVisible();

  // Effacé pour de bon, avec le mot de passe.
  await putInTrash(page, lamp.deviceId);
  await goTo(page, 'Corbeille');
  await trash.getByRole('button', { name: 'Effacer Lampe pour de bon' }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Votre mot de passe Kiwibi').fill(password);
  await dialog.getByRole('button', { name: 'Effacer' }).click();
  await expect(dialog).toBeHidden();
  await expect(trash.getByText('La corbeille est vide.')).toBeVisible();
});
