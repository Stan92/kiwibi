import { expect, test } from '@playwright/test';

test('un lien faux est refusé sans connexion', async ({ page }) => {
  await page.goto('/unsubscribe#jeton-invente');
  await expect(page.getByRole('alert')).toContainText("Ce lien n'est pas valable.");
  // Le jeton ne reste pas dans l'adresse.
  expect(new URL(page.url()).hash).toBe('');
});

test('le lien coupe une catégorie et « Annuler » la remet', async ({ page }) => {
  // Les e-mails sont neutralisés pendant les essais : la réponse du serveur est simulée (les essais serveur la vérifient).
  await page.route('**/api/unsubscribe**', (route) => route.fulfill({ json: { list: 'automations' } }));
  await page.goto('/unsubscribe#jeton');
  await expect(page.getByRole('status')).toContainText('Vous ne recevrez plus les e-mails « Automatismes ».');
  if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/desabonnement-${test.info().project.name}.png` });
  await page.getByRole('button', { name: 'Annuler' }).click();
  await expect(page.getByRole('status')).toContainText('Les e-mails « Automatismes » reviennent.');
  await expect(page.getByRole('link', { name: 'Gérer mes choix' })).toHaveAttribute('href', '/account?tab=notifications');
});
