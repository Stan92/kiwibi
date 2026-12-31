import { expect, test } from '@playwright/test';
import { password, signUp } from './kiwibi';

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
