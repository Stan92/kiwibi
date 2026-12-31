import { expect, test } from '@playwright/test';
import { signUp } from './kiwibi';

test("un client écrit au support depuis le menu de son profil, voit ce qui part avec, puis ferme sa demande", async ({ page }) => {
  await signUp(page);
  await page.goto('/');
  await page.getByRole('button', { name: 'Mon profil' }).click();
  await page.getByRole('link', { name: 'Aide et support' }).click();
  await expect(page.getByText("Vous n'avez écrit aucune demande.")).toBeVisible();

  await page.getByRole('button', { name: 'Écrire au support' }).click();
  const dialog = page.getByRole('dialog');
  // Ce qui part est montré avant l'envoi : la version, la page d'où l'on écrit.
  await expect(dialog.getByText('/support', { exact: true })).toBeVisible();
  await dialog.getByRole('button', { name: 'Envoyer' }).click();
  await expect(dialog.getByText('Écrivez votre message.')).toBeVisible();
  await dialog.getByLabel('Sujet').selectOption({ label: 'Mon compte' });
  await dialog.getByLabel('Votre message').fill("Je ne trouve pas où changer l'adresse de mon lieu.");
  await dialog.getByRole('button', { name: 'Envoyer' }).click();
  await expect(dialog).toBeHidden();

  // La demande s'ouvre : elle attend une réponse.
  await expect(page.getByRole('heading', { name: 'Mon compte', level: 1 })).toBeVisible();
  await expect(page.getByText('En attente de réponse')).toBeVisible();
  await expect(page.getByText("Je ne trouve pas où changer l'adresse de mon lieu.")).toBeVisible();

  await page.getByRole('button', { name: 'Fermer la demande' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Fermer la demande' }).click();
  await expect(page.getByText('Fermée', { exact: true })).toBeVisible();
  await expect(page.getByLabel('Écrire de nouveau (la demande sera rouverte)')).toBeVisible();

  await page.getByRole('link', { name: 'Aide et support' }).click();
  await expect(page.getByRole('region', { name: 'Mes demandes' }).getByRole('link')).toContainText('Fermée');
});
