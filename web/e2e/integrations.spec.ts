import { expect, test } from '@playwright/test';
import { choose, goTo, password, signUp } from './kiwibi';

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

test('un accès en lecture se crée, montre sa clé une fois, et un tableur lit avec elle', async ({ page, request }, info) => {
  const user = await signUp(page);
  await user.addPlace('Garage');
  await page.goto('/integrations');
  const access = page.getByRole('region', { name: 'Accès en lecture' });
  await expect(access).toContainText('Aucun accès pour le moment.');

  await access.getByRole('button', { name: 'Créer un accès' }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Nom').fill('Excel du garage');
  await dialog.getByLabel('Garage').check();
  // Ce que le navigateur y écrirait de lui-même n'est pas une date : le champ se vide.
  const lastDay = dialog.getByLabel('Dernier jour (facultatif)');
  await lastDay.fill('personne@example.com');
  await lastDay.press('Tab');
  await expect(lastDay).toHaveValue('');
  await dialog.getByLabel('Votre mot de passe Kiwibi').fill('Pas-le-bon-1');
  await dialog.getByRole('button', { name: 'Créer' }).click();
  await expect(dialog.getByRole('alert')).toBeVisible();
  await dialog.getByLabel('Votre mot de passe Kiwibi').fill(password);
  await dialog.getByRole('button', { name: 'Créer' }).click();

  const guide = page.getByRole('dialog', { name: 'Lire vos mesures depuis un autre outil' });
  await expect(guide.getByLabel('Votre clé')).toHaveValue(/^kiwibi_/);
  const key = await guide.getByLabel('Votre clé').inputValue();
  // En français, un tableur ne comprend que « 21,5 ».
  await expect(guide.getByLabel('Adresse à coller')).toHaveValue(/\/api\/data\/v1\/measures\?days=30&format=csv&decimal=comma$/);
  if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/acces-cle-${info.project.name}.png` });
  await guide.getByRole('button', { name: 'Appareils' }).click();
  await expect(guide.getByLabel('Adresse à coller')).toHaveValue(/\/api\/data\/v1\/devices\?/);
  const address = await guide.getByLabel('Adresse à coller').inputValue();
  expect((await request.get(address)).status()).toBe(401);
  const basic = { Authorization: `Basic ${Buffer.from(`kiwibi:${key}`).toString('base64')}` };
  expect(await (await request.get(address, { headers: basic })).text()).toContain('deviceId;device;place;room;online;lastSeenAt');
  await guide.getByRole('button', { name: 'Un programme' }).click();
  await expect(guide.getByLabel('Une commande pour essayer')).toHaveValue(/^curl -H "Authorization: Bearer VOTRE_CLÉ"/);
  await guide.getByRole('button', { name: 'Terminé' }).click();
  await expect(guide).toBeHidden();

  await page.reload();
  await expect(access).toContainText('Excel du garage');
  await expect(access).toContainText('Garage');
  await expect(access).toContainText(`clé finissant par ${key.slice(-4)}`);
  await expect(access).toContainText('Dernière lecture');
  if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/acces-liste-${info.project.name}.png` });
  // La marche à suivre se relit, pas la clé.
  await choose(access, 'Marche à suivre pour Excel du garage');
  await expect(guide.getByLabel('Adresse à coller')).toBeVisible();
  await expect(guide.getByLabel('Votre clé')).toBeHidden();
  await guide.getByRole('button', { name: 'Terminé' }).click();
  await expect(guide).toBeHidden();

  await choose(access, 'Retirer Excel du garage');
  await page.getByRole('dialog').getByRole('button', { name: 'Retirer' }).click();
  await expect(access).toContainText('Aucun accès pour le moment.');
  expect((await request.get(address, { headers: basic })).status()).toBe(401);
});
