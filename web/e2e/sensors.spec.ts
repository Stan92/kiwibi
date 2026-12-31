import { expect, test } from '@playwright/test';
import { choose, signUp } from './kiwibi';

test('des capteurs du commerce s\'ajoutent à la suite et attendent dans leur onglet', async ({ page }, info) => {
  test.slow();
  const shot = async (name: string) => {
    if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/capteurs-${name}-${info.project.name}.png` });
  };
  const user = await signUp(page);
  await user.addPlace('Magasin');
  await page.goto('/devices');
  // Sans capteur à qualifier, pas d'onglet.
  await expect(page.getByRole('tab')).toHaveCount(0);

  await page.getByRole('button', { name: 'Capteur du commerce' }).click();
  const add = page.getByRole('dialog', { name: 'Ajouter un capteur du commerce' });
  await add.getByLabel('Son nom').fill('Réserve');
  await shot('ajouter');
  await add.getByRole('button', { name: 'Ajouter', exact: true }).click();

  const access = page.getByRole('dialog', { name: 'Réserve' });
  await expect(access.getByLabel('Serveur')).toHaveValue('capteurs.example');
  await expect(access.getByLabel('Port')).toHaveValue('8884');
  await expect(access.getByLabel("Nom d'utilisateur")).toHaveValue(/^reserve-[a-z0-9]{6}$/);
  await expect(access.getByLabel('Mot de passe')).toHaveValue(/^[a-z0-9]{24}$/);
  await expect(access.getByRole('status')).toContainText('Kiwibi attend son premier message');
  await shot('acces');

  // Rien n'oblige à attendre : le suivant, au même endroit.
  await access.getByRole('button', { name: 'Ajouter le suivant' }).click();
  await expect(access).toBeHidden();
  await add.getByLabel('Son nom').fill('Vitrine');
  await add.getByRole('button', { name: 'Ajouter', exact: true }).click();
  await page.getByRole('dialog', { name: 'Vitrine' }).getByRole('button', { name: 'Plus tard' }).click();

  await expect(page.getByRole('tab', { name: 'À qualifier' })).toHaveAttribute('aria-selected', 'true');
  await expect(page.getByRole('tab', { name: 'À qualifier' })).toContainText('2');
  const silent = page.getByRole('region', { name: 'Pas encore de message' });
  await expect(silent.getByRole('listitem')).toHaveCount(2);

  // Un exemple tiré d'une notice se lit sans le capteur.
  const row = silent.getByRole('listitem').filter({ hasText: 'Réserve' });
  await choose(row, 'Coller un exemple pour Réserve');
  const example = page.getByRole('dialog', { name: 'Coller un exemple de message' });
  await example.getByRole('button', { name: 'Ajouter' }).click();
  await expect(example.getByRole('alert')).toContainText('Collez un message.');
  await example.getByLabel('Le message').fill('{"capteur":{"temp":21.4,"hum":48},"porte":"open"}');
  await example.getByLabel('Son adresse MQTT').fill('usine/reserve/etat');
  await example.getByRole('button', { name: 'Ajouter' }).click();
  const messages = page.getByRole('dialog', { name: 'Messages de Réserve' });
  await expect(messages).toContainText('usine/reserve/etat');
  await expect(messages).toContainText('Exemple collé');
  await expect(messages.locator('pre')).toContainText('"temp": 21.4');
  await shot('messages');
  await messages.getByRole('button', { name: 'Fermer' }).last().click();
  await expect(messages).toBeHidden();
  const ready = page.getByRole('region', { name: 'Messages à lire' });
  await expect(ready).toContainText('Un exemple à lire ; rien reçu du capteur');
  await shot('onglet');

  // Suspendu, puis un nouveau mot de passe, puis supprimé.
  await choose(ready, "Suspendre l'accès de Réserve");
  await expect(ready).toContainText('Suspendu');
  await choose(ready, 'Changer le mot de passe de Réserve');
  await page.getByRole('dialog').getByRole('button', { name: 'Changer le mot de passe' }).click();
  await expect(access.getByLabel('Mot de passe')).toHaveValue(/^[a-z0-9]{24}$/);
  await access.getByRole('button', { name: 'Terminé' }).click();
  await expect(access).toBeHidden();
  for (const [region, name] of [[ready, 'Réserve'], [silent, 'Vitrine']] as const) {
    await choose(region, `Supprimer ${name}`);
    await page.getByRole('dialog').getByRole('button', { name: 'Supprimer' }).click();
    await expect(region).toBeHidden();
  }
  // Le dernier parti, l'onglet aussi : retour à la liste.
  await expect(page.getByRole('tab')).toHaveCount(0);
  await expect(page.getByRole('region', { name: 'Liste des appareils' })).toBeVisible();
});
