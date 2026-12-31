import { expect, test } from '@playwright/test';
import { choose, goTo, signUp } from './kiwibi';

test('un webhook se crée, montre son secret une fois, et son essai se lit dans le journal', async ({ page }, info) => {
  test.slow();
  const user = await signUp(page);
  await user.addPlace('Garage');
  await page.goto('/');
  await goTo(page, 'Intégrations');
  await expect(page.getByText('Aucun webhook pour le moment.')).toBeVisible();

  await page.getByRole('button', { name: 'Ajouter un webhook' }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Nom').fill('Mon n8n');
  // Une adresse privée est refusée.
  await dialog.getByLabel('Adresse à appeler').fill('https://192.168.50.10/webhook/porte');
  await dialog.getByLabel('Un appareil passe hors ligne').check();
  await dialog.getByRole('button', { name: 'Ajouter' }).click();
  await expect(dialog).toContainText('joignable depuis Internet');
  // Un nom qui n'existe pas : l'essai échouera sans rien appeler.
  await dialog.getByLabel('Adresse à appeler').fill('https://kiwibi-e2e.invalid/webhook/porte');
  await dialog.getByRole('button', { name: 'Ajouter' }).click();

  const secret = page.getByRole('dialog', { name: 'Secret du webhook' });
  await expect(secret.getByLabel('Secret')).toHaveValue(/^whsec_/);
  await secret.getByRole('button', { name: 'Terminé' }).click();
  await expect(secret).toBeHidden();

  const hooks = page.getByRole('region', { name: 'Webhooks' });
  await expect(hooks).toContainText('Mon n8n');
  await expect(hooks).toContainText("Une alerte s'ouvre");
  await expect(hooks).toContainText('Tout le compte');
  await choose(hooks, 'Envoyer un essai à Mon n8n');
  await expect(page.getByRole('status').filter({ hasText: 'Essai envoyé à « Mon n8n »' })).toBeVisible();
  await expect(hooks).toContainText('En échec', { timeout: 20_000 });
  if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/integrations-${info.project.name}.png`, fullPage: true });

  await choose(hooks, 'Journal des envois de Mon n8n');
  const log = page.getByRole('dialog', { name: 'Journal des envois' });
  await expect(log).toContainText('Échec, nouvel essai prévu');
  await expect(log).toContainText('Connexion impossible');
  await log.getByRole('button', { name: 'Voir le contenu envoyé' }).click();
  await expect(log).toContainText('"type": "test"');
  await log.getByRole('button', { name: 'Fermer' }).last().click();
  await expect(log).toBeHidden();

  // En pause, puis supprimé.
  await choose(hooks, 'Mettre en pause Mon n8n');
  await expect(hooks).toContainText('En pause');
  await choose(hooks, 'Supprimer Mon n8n');
  await page.getByRole('dialog').getByRole('button', { name: 'Supprimer' }).click();
  await expect(page.getByText('Aucun webhook pour le moment.')).toBeVisible();
});
