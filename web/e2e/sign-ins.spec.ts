import { expect, test } from '@playwright/test';
import { goTo, signUp } from './kiwibi';

test('lire le journal des connexions et le filtrer', async ({ page }, info) => {
  const account = await signUp(page);
  // Quelqu'un essaie un mauvais mot de passe.
  const refused = await page.request.post('/api/auth/login', { data: { email: account.email, password: 'Mauvais-mot-de-passe-1' } });
  expect(refused.status()).toBe(400);

  await page.goto('/dashboard');
  await goTo(page, 'Connexions');
  const journal = page.getByRole('region', { name: 'Journal des connexions' });
  const rows = journal.getByRole('row').filter({ hasText: 'Dominique Durand' });
  await expect(rows).toHaveCount(2);
  await expect(rows.first()).toContainText('Mauvais mot de passe');
  await expect(rows.first()).toContainText(/127\.0\.0\.1|::1/);
  await expect(rows.last()).toContainText('Réussie');
  if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/connexions-${info.project.name}.png`, fullPage: true });

  await page.getByLabel('Résultat').selectOption({ label: 'Refusées' });
  await expect(rows).toHaveCount(1);
  await expect(rows).toContainText('Mauvais mot de passe');
  await page.getByRole('button', { name: 'Tout montrer' }).click();
  await expect(rows).toHaveCount(2);

  await page.getByPlaceholder('Nom ou adresse e-mail').fill('personne-de-ce-nom');
  await expect(journal.getByText('Aucune connexion ne correspond.')).toBeVisible();
});
