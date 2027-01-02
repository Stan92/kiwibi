import { expect, test } from '@playwright/test';
import { signUp } from './kiwibi';

test('choisir de recevoir ses mesures, puis y renoncer', async ({ page }) => {
  await signUp(page);
  await page.goto('/account?tab=notifications');
  const card = page.getByRole('region', { name: 'Mes mesures par e-mail' });
  const daily = card.getByRole('checkbox', { name: 'Chaque jour' });
  await expect(daily).toBeEnabled();
  await expect(daily).not.toBeChecked();
  await expect(card.getByText('Les appareils')).toHaveCount(0);

  await daily.check();
  await card.getByRole('checkbox', { name: 'Chaque mois' }).check();
  await card.getByRole('button', { name: 'CSV' }).click();
  await card.getByRole('button', { name: 'Ceux que je choisis' }).click();
  await card.getByRole('button', { name: 'Enregistrer' }).click();
  await expect(card.getByRole('alert')).toContainText('Ajoutez au moins un appareil.');
  if (process.env['SHOTS']) {
    await card.scrollIntoViewIfNeeded();
    await card.screenshot({ path: `${process.env['SHOTS']}/reading-mails-${test.info().project.name}.png` });
  }
  await card.getByRole('button', { name: 'Tous mes appareils' }).click();
  await card.getByRole('button', { name: 'Enregistrer' }).click();
  await expect(card.getByRole('status')).toContainText('Choix enregistré.');
  await expect(card).toContainText(/Prochain\s: .* à 07:00/);

  await page.reload();
  await expect(daily).toBeChecked();
  await expect(card.getByRole('checkbox', { name: 'Chaque semaine' })).not.toBeChecked();
  await expect(card.getByRole('button', { name: 'CSV' })).toHaveAttribute('aria-pressed', 'true');
  await daily.uncheck();
  await card.getByRole('checkbox', { name: 'Chaque mois' }).uncheck();
  await card.getByRole('button', { name: 'Enregistrer' }).click();
  await expect(card.getByRole('status')).toContainText('Choix enregistré.');
  await page.reload();
  await expect(daily).toBeEnabled();
  await expect(daily).not.toBeChecked();
});

test('un lien de téléchargement incomplet le dit', async ({ page }) => {
  await signUp(page);
  await page.goto('/readings');
  await expect(page.getByText('Ce lien est incomplet.')).toBeVisible();
});
