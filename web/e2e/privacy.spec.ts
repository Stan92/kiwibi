import { expect, test } from '@playwright/test';
import { logIn, password, signUp } from './kiwibi';

test('exporter ses données, puis supprimer son compte', async ({ page }, info) => {
  const account = await signUp(page);
  await account.addDevice('Salon', (await account.addPlace('Maison')).id);
  await page.goto('/account?tab=data');
  const card = page.getByRole('region', { name: 'Mes données' });
  const dialog = page.getByRole('dialog');
  await expect(card).toContainText('tout le compte «\u00a0Famille Durand\u00a0»');

  // Un mauvais mot de passe : la fenêtre reste ouverte et dit pourquoi.
  await card.getByRole('button', { name: 'Exporter mes données' }).click();
  await dialog.getByLabel('Votre mot de passe Kiwibi').fill('Autre-mot-de-passe-9');
  await dialog.getByRole('button', { name: 'Exporter' }).click();
  await expect(dialog.getByRole('alert')).toContainText("n'est pas le bon");

  await dialog.getByLabel('Votre mot de passe Kiwibi').fill(password);
  const [download] = await Promise.all([page.waitForEvent('download'), dialog.getByRole('button', { name: 'Exporter' }).click()]);
  expect(download.suggestedFilename()).toMatch(/^kiwibi-\d{4}-\d{2}-\d{2}\.zip$/);
  // Une archive ZIP commence par « PK ».
  const chunks: Buffer[] = [];
  for await (const chunk of await download.createReadStream()) chunks.push(chunk as Buffer);
  expect(Buffer.concat(chunks).subarray(0, 2).toString()).toBe('PK');
  await expect(dialog).toBeHidden();
  await expect(card.getByRole('status')).toContainText("L'archive est enregistrée");

  await card.getByRole('button', { name: 'Supprimer mon compte' }).click();
  await expect(dialog).toContainText('tous ses utilisateurs');
  await dialog.getByLabel('Votre mot de passe Kiwibi').fill(password);
  // Sans la case cochée, rien ne part.
  await dialog.getByRole('button', { name: 'Supprimer définitivement' }).click();
  await expect(dialog.getByRole('alert')).toContainText('Cochez la case');
  if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/donnees-${info.project.name}.png` });
  await dialog.getByLabel('Je veux tout effacer').check();
  await dialog.getByRole('button', { name: 'Supprimer définitivement' }).click();

  await expect(page).toHaveURL(/\/login\?deleted=1$/);
  await expect(page.getByRole('status')).toContainText('Votre compte est supprimé');
  await logIn(page, account.email);
  await expect(page.getByRole('alert')).toBeVisible();
  await expect(page).toHaveURL(/\/login/);
});
