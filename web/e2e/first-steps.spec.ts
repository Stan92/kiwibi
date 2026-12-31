import { expect, test } from '@playwright/test';
import { plugIn, signUp } from './kiwibi';

test('les premiers pas mènent du compte neuf à la première carte en ligne, sans quitter le tableau de bord', async ({ page }) => {
  await signUp(page);
  await page.goto('/dashboard');

  const steps = page.getByRole('region', { name: 'Premiers pas' });
  const dialog = page.getByRole('dialog');
  // Le résumé du tableau de bord peut mettre quelques secondes quand toute la série tourne.
  await expect(steps).toContainText('Créer un lieu (à faire maintenant)', { timeout: 15_000 });

  await steps.getByRole('button', { name: 'Créer un lieu' }).click();
  await dialog.getByLabel('Nom').fill('Maison');
  await dialog.getByRole('button', { name: 'Ajouter' }).click();
  await expect(dialog).toBeHidden();
  await expect(steps).toContainText('Créer un lieu (fait)');

  await steps.getByRole('button', { name: 'Ajouter un appareil' }).click();
  await dialog.getByLabel('Nom').fill('Lampe');
  await dialog.getByRole('button', { name: 'Ajouter' }).click();
  await expect(dialog.getByRole('img', { name: 'QR code à scanner' })).toBeVisible();
  await dialog.getByRole('button', { name: "J'ai copié le code" }).click();
  await expect(dialog).toBeHidden();
  await expect(steps).toContainText('« Lampe » attend sa carte');

  // Le code d'origine n'est plus affiché : la dernière étape en crée un nouveau.
  await steps.getByRole('button', { name: 'Afficher le code' }).click();
  await dialog.getByRole('button', { name: 'Relier une carte' }).click();
  await dialog.getByText("Saisir l'identifiant et la clé séparément").click();
  const access = {
    deviceId: await dialog.getByLabel('Identifiant').inputValue(),
    key: await dialog.getByLabel('Clé', { exact: true }).inputValue(),
  };
  await dialog.getByRole('button', { name: "J'ai copié le code" }).click();
  await expect(dialog).toBeHidden();

  const unplug = plugIn(access);
  try {
    // Sans recharger la page : la carte se connecte, et les premiers pas laissent la place à l'accueil.
    await expect(steps).toBeHidden({ timeout: 20_000 });
    await expect(page.getByRole('region', { name: 'Tout va bien' })).toContainText('Votre appareil répond. Aucune alerte.');
  } finally {
    unplug();
  }
});
