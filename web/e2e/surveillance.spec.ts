import { expect, Page, test } from '@playwright/test';
import { openJournal, setTime, signUp, timeOf } from './kiwibi';

const shot = async (page: Page, name: string) => {
  if (!process.env['SHOTS']) return;
  await page.waitForTimeout(400);
  await page.screenshot({ path: `${process.env['SHOTS']}/${name}-${test.info().project.name}.png` });
};

test("une caméra se met en pause à certaines heures, et reprend quand la maison se vide", async ({ page }) => {
  const user = await signUp(page);
  const place = await user.addPlace('Maison');
  const camera = { id: (await user.addCamera('Salon', place.id)).deviceId };
  await user.put(`/api/modes/${place.id}/settings`, { enabled: true, nightFrom: null, nightTo: null, timeZone: 'Europe/Paris', scenes: {}, forAssistant: false });
  await page.goto(`/devices/${camera.id}`);

  const card = page.getByRole('region', { name: 'Surveillance' });
  await expect(card).toContainText('Elle surveille tout le temps.');
  await card.getByRole('button', { name: 'Régler la surveillance' }).click();
  const dialog = page.getByRole('dialog');
  await expect(dialog.getByRole('button', { name: 'Absent' })).toHaveAttribute('aria-pressed', 'true');
  await expect(dialog.getByRole('button', { name: 'Nuit' })).toHaveAttribute('aria-pressed', 'false');
  await dialog.getByRole('radio', { name: 'En pause à certaines heures' }).check();
  // Un jour entier, tous les jours : l'heure de l'essai ne change rien.
  const slot = dialog.getByRole('group', { name: 'Plage de pause 1' });
  await shot(page, 'surveillance-reglage');
  await setTime(slot.getByRole('group', { name: 'Début de la pause' }), '00:00');
  await setTime(slot.getByRole('group', { name: 'Fin de la pause' }), '00:00');
  await dialog.getByRole('button', { name: 'Ajouter une plage' }).click();
  await expect(dialog.getByRole('group', { name: 'Plage de pause 2' })).toBeVisible();
  for (const day of ['Lundi', 'Mardi', 'Mercredi', 'Jeudi', 'Vendredi', 'Samedi', 'Dimanche'])
    await dialog.getByRole('group', { name: 'Plage de pause 2' }).getByRole('button', { name: day }).click();
  await dialog.getByRole('button', { name: 'Enregistrer' }).click();
  await expect(dialog.getByRole('alert')).toContainText('au moins un jour');
  await dialog.getByRole('group', { name: 'Plage de pause 2' }).getByRole('button', { name: 'Retirer cette plage' }).click();
  await dialog.getByRole('button', { name: 'Enregistrer' }).click();
  await expect(dialog).toBeHidden();

  await expect(card).toContainText('En pause');
  await expect(card).toContainText('En mode « Absent », elle surveillerait.');
  await card.getByText('Ses heures de pause').click();
  await shot(page, 'surveillance-pause');

  // « Vacances » sans délai : elle reprend aussitôt, et la page le dit d'elle-même.
  await card.getByRole('button', { name: 'Régler la surveillance' }).click();
  expect(await timeOf(slot.getByRole('group', { name: 'Fin de la pause' }))).toBe('00:00');
  await dialog.getByLabel('Quand vous partez, elle reprend').selectOption({ label: 'Tout de suite' });
  await dialog.getByRole('button', { name: 'Enregistrer' }).click();
  await expect(dialog).toBeHidden();
  await user.post(`/api/modes/${place.id}`, { mode: 'vacation', until: null });
  await expect(card).toContainText("Mode « Vacances » : elle surveille, quelle que soit l'heure.", { timeout: 15_000 });
  await openJournal(page, 'Événements');
  await expect(page.getByText('Surveillance en pause')).toBeVisible();
  await expect(page.getByText('Surveillance reprise')).toBeVisible();
});

test('le lieu, en haut de la fiche, ouvre une petite carte', async ({ page }) => {
  const user = await signUp(page);
  const device = { id: (await user.addDevice('Salon', (await user.addPlace('Maison', { latitude: 48.8566, longitude: 2.3522 })).id)).deviceId };
  await page.goto(`/devices/${device.id}`);
  const dialog = page.getByRole('dialog');
  await page.getByRole('button', { name: 'Maison', exact: true }).click();
  await expect(dialog.locator('.kb-pin')).toBeInViewport();
  await expect(dialog).toContainText('La position de son lieu');
  await shot(page, 'lieu-carte');
  await dialog.getByRole('button', { name: 'Déplacer' }).click();
  await expect(dialog.getByText('Position (facultatif)')).toBeVisible();
  await dialog.getByRole('button', { name: 'Annuler' }).click();
  await expect(dialog).toBeHidden();
  await page.getByRole('button', { name: 'Maison', exact: true }).click();
  await dialog.getByRole('link', { name: 'Ouvrir la grande carte' }).click();
  await expect(page).toHaveURL(new RegExp(`/map\\?device=${device.id}`));
  await expect(dialog).toBeHidden();
});
