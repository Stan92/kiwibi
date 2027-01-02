import { expect, test } from '@playwright/test';
import { addKey, password, signUp } from './kiwibi';

test("enregistrer, remplacer et retirer la clé d'un service d'IA", async ({ page }, info) => {
  await signUp(page);
  await page.goto('/account?tab=apps');
  const card = page.getByRole('region', { name: 'Intelligence artificielle' });
  await expect(card.getByText('Aucune clé')).toHaveCount(2);
  const dialog = page.getByRole('dialog');
  const field = card.getByLabel('Clé API').first();

  // Une clé que le service refuse n'est pas gardée ; ce qui était tapé reste là pour être corrigé.
  await field.fill('sk-essai-refusee-0123456789abcd');
  await card.getByRole('button', { name: 'Enregistrer' }).first().click();
  await dialog.getByLabel('Votre mot de passe Kiwibi').fill(password);
  await dialog.getByRole('button', { name: 'Enregistrer' }).click();
  await expect(dialog.getByRole('alert')).toContainText('refuse cette clé');
  await dialog.getByRole('button', { name: 'Annuler' }).click();
  await expect(dialog).toBeHidden();
  await expect(card.getByText('Aucune clé')).toHaveCount(2);

  await field.fill('sk-essai-valide-0123456789wxyz');
  await card.getByRole('button', { name: 'Enregistrer' }).first().click();
  await dialog.getByLabel('Votre mot de passe Kiwibi').fill(password);
  await dialog.getByRole('button', { name: 'Enregistrer' }).click();
  await expect(dialog).toBeHidden();
  await expect(card.getByText('finit par wxyz')).toBeVisible();
  // La clé ne reste nulle part dans la page.
  await expect(card.getByLabel('Nouvelle clé')).toHaveValue('');
  expect(await page.content()).not.toContain('sk-essai-valide');
  if (process.env['SHOTS']) await card.screenshot({ path: `${process.env['SHOTS']}/cles-ia-${info.project.name}.png` });

  await card.getByRole('button', { name: 'Retirer la clé Claude (Anthropic)' }).click();
  await dialog.getByLabel('Votre mot de passe Kiwibi').fill(password);
  await dialog.getByRole('button', { name: 'Retirer' }).click();
  await expect(dialog).toBeHidden();
  await expect(card.getByText('Aucune clé')).toHaveCount(2);
});

test("l'IA du compte répond à la place des autres", async ({ page }, info) => {
  await signUp(page);
  const card = await addKey(page, 'sk-essai-valide-0123456789wxyz');
  const dialog = page.getByRole('dialog');
  const shot = async (name: string) => {
    if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/ia-du-compte-${name}-${info.project.name}.png` });
  };
  await card.getByRole('button', { name: 'Utiliser votre propre IA' }).click();
  // Une adresse qui ne parle pas comme OpenAI, puis la bonne, sans « /v1 ».
  await dialog.getByLabel('Adresse du service').fill('http://127.0.0.1:5142/mbmap/rien');
  await dialog.getByRole('button', { name: 'Chercher les modèles' }).click();
  await expect(dialog.getByRole('alert')).toContainText('pas comme OpenAI');
  await dialog.getByLabel('Adresse du service').fill('http://127.0.0.1:5142/own');
  await dialog.getByRole('button', { name: 'Chercher les modèles' }).click();
  await expect(dialog.getByLabel('Adresse du service')).toHaveValue('http://127.0.0.1:5142/own/v1');

  // Un modèle qui oublie le début du texte n'est pas gardé.
  await dialog.getByLabel('Modèle').selectOption('petit');
  await dialog.getByLabel('Votre mot de passe Kiwibi').fill(password);
  await dialog.getByRole('button', { name: 'Essayer et enregistrer' }).click();
  await expect(dialog.getByRole('alert')).toContainText('32 000 jetons');
  await shot('fenetre');
  await dialog.getByLabel('Modèle').selectOption('granite');
  await dialog.getByRole('button', { name: 'Essayer et enregistrer' }).click();
  await expect(dialog).toBeHidden();
  await expect(card.getByText('En service')).toBeVisible();
  await card.getByText('En service').scrollIntoViewIfNeeded();
  await shot('carte');

  // Elle répond, alors que la clé de Claude est toujours là ; le volet dit où vont les questions.
  await page.goto('/devices');
  await page.getByRole('button', { name: 'Assistant', exact: true }).click();
  const panel = page.getByRole('region', { name: 'Assistant' });
  await expect(panel.getByText('127.0.0.1')).toBeVisible();
  await panel.getByRole('button', { name: "J'ai compris" }).click();
  await panel.getByLabel('Votre question').fill('Bonjour ?');
  await panel.getByLabel('Votre question').press('Enter');
  await expect(panel.getByText("Réponse de l'IA du compte.")).toBeVisible({ timeout: 15_000 });
  // La voix partirait chez l'éditeur du navigateur : pas de dictée.
  await expect(panel.getByRole('button', { name: 'Dicter' })).toBeHidden();

  await page.goto('/account?tab=apps');
  await card.getByRole('button', { name: 'Retirer votre propre IA' }).click();
  await dialog.getByLabel('Votre mot de passe Kiwibi').fill(password);
  await dialog.getByRole('button', { name: 'Retirer' }).click();
  await expect(dialog).toBeHidden();
  await expect(card.getByRole('button', { name: 'Utiliser votre propre IA' })).toBeVisible();
  await page.getByRole('button', { name: 'Assistant', exact: true }).click();
  await expect(panel.getByRole('button', { name: 'Dicter' })).toBeVisible();
});
