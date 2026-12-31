import { expect, test } from '@playwright/test';
import { signUp } from './kiwibi';

test('la recherche globale trouve une page sans accent, se pilote au clavier et garde les récentes', async ({ page }) => {
  await signUp(page);
  await page.goto('/');

  // La loupe de la barre du haut, sur tous les écrans.
  await page.getByRole('button', { name: 'Rechercher (Ctrl+K)' }).click();
  const field = page.getByRole('combobox', { name: 'Rechercher' });
  await expect(field).toBeFocused();
  await field.fill('historique reglages');
  await expect(page.getByRole('option', { name: /Historique/ })).toHaveAttribute('aria-selected', 'true');
  await field.press('Enter');
  await expect(page).toHaveURL(/\/history$/);
  await expect(page.getByRole('dialog', { name: 'Rechercher' })).toHaveCount(0);

  // Au clavier : « / » hors d'un champ, Échap pour fermer ; l'ouverte précédente revient en tête.
  await page.locator('body').press('/');
  await expect(page.getByRole('group', { name: 'Récemment ouverts' }).getByRole('option', { name: /Historique/ })).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(page.getByRole('dialog', { name: 'Rechercher' })).toHaveCount(0);

  // Une action : le thème change sur place.
  await page.keyboard.press('Control+k');
  await page.getByRole('combobox', { name: 'Rechercher' }).fill('sombre');
  await page.getByRole('option', { name: 'Thème sombre' }).click();
  await expect(page.locator('html')).toHaveAttribute('data-bs-theme', 'dark');

  await page.keyboard.press('Control+k');
  await page.getByRole('combobox', { name: 'Rechercher' }).fill('zzzz');
  await expect(page.getByText('Rien trouvé.')).toBeVisible();
});

test("la recherche globale trouve un appareil et un lieu, même avec une faute de frappe", async ({ page }) => {
  const account = await signUp(page);
  const place = await account.addPlace('Véranda');
  const device = await account.addDevice('Thermomètre du jardin', place.id);
  await page.goto('/');
  await page.getByRole('button', { name: 'Rechercher (Ctrl+K)' }).click();
  const field = page.getByRole('combobox', { name: 'Rechercher' });
  await field.fill('thermometre');
  await expect(page.getByRole('option', { name: /Thermomètre du jardin/ })).toContainText('Véranda');
  await field.press('Enter');
  await expect(page).toHaveURL(new RegExp(`/devices/${device.deviceId}$`));

  await page.keyboard.press('Control+k');
  await page.getByRole('combobox', { name: 'Rechercher' }).fill('verandda');
  await page.getByRole('group', { name: 'Lieux' }).getByRole('option', { name: /Véranda/ }).click();
  await expect(page).toHaveURL(/\/devices\?place=/);
});
