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
  // Ce qu'il contient s'ouvre aussitôt ; on peut remettre à plus tard.
  const qualify = page.getByRole('dialog', { name: 'Qualifier Réserve' });
  await expect(qualify.getByLabel('Ce que veut dire capteur.temp')).toHaveValue('m:temperature');
  await qualify.getByRole('button', { name: 'Annuler' }).click();
  await expect(qualify).toBeHidden();
  const ready = page.getByRole('region', { name: 'Messages à lire' });
  await expect(ready).toContainText('Un exemple à lire ; rien reçu du capteur');
  await shot('onglet');
  await choose(ready, 'Voir les messages de Réserve');
  const messages = page.getByRole('dialog', { name: 'Messages de Réserve' });
  await expect(messages).toContainText('usine/reserve/etat');
  await expect(messages).toContainText('Exemple collé');
  await expect(messages.locator('pre')).toContainText('"temp": 21.4');
  await shot('messages');
  await messages.getByRole('button', { name: 'Fermer' }).last().click();
  await expect(messages).toBeHidden();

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

test('qualifier un capteur du commerce en fait un appareil', async ({ page }, info) => {
  test.slow();
  const shot = async (name: string) => {
    if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/qualifier-${name}-${info.project.name}.png` });
  };
  const user = await signUp(page);
  await user.addPlace('Magasin');
  await page.goto('/devices');
  await page.getByRole('button', { name: 'Capteur du commerce' }).click();
  const add = page.getByRole('dialog', { name: 'Ajouter un capteur du commerce' });
  await add.getByLabel('Son nom').fill('Réserve');
  await add.getByRole('button', { name: 'Ajouter', exact: true }).click();
  await page.getByRole('dialog', { name: 'Réserve' }).getByRole('button', { name: 'Plus tard' }).click();
  await choose(page.getByRole('region', { name: 'Pas encore de message' }), 'Coller un exemple pour Réserve');
  const example = page.getByRole('dialog', { name: 'Coller un exemple de message' });
  await example.getByLabel('Le message').fill('{"capteur":{"temp":21.4,"hum":48},"porte":"open","debit":3.25,"seq":1042}');
  await example.getByLabel('Son adresse MQTT').fill('usine/reserve/etat');
  await example.getByRole('button', { name: 'Ajouter' }).click();

  // Ce que Kiwibi a reconnu est déjà rempli ; le reste attend, replié.
  const qualify = page.getByRole('dialog', { name: 'Qualifier Réserve' });
  await expect(qualify.getByLabel('Ce que veut dire capteur.temp')).toHaveValue('m:temperature');
  await expect(qualify.getByLabel('Ce que veut dire capteur.hum')).toHaveValue('m:humidity');
  await expect(qualify.getByLabel('Ce que veut dire porte')).toHaveValue('opening');
  await expect(qualify.getByLabel('« Fermée » quand il écrit')).toHaveValue('closed');
  const result = qualify.getByRole('region', { name: 'Ce que cela donnerait' });
  await expect(result).toContainText(/Température 21,4\s°C · Humidité 48\s% · Ouverture\s: Ouverte/);
  await shot('reconnu');

  // Une mesure que personne ne connaît : on la nomme, et l'aperçu suit.
  await qualify.getByText('Valeurs laissées de côté (2)').click();
  await expect(qualify.getByText("Parle du message, pas de ce qu'il mesure")).toBeVisible();
  await qualify.getByLabel('Ce que veut dire debit').selectOption({ label: 'Une autre mesure…' });
  await expect(result).toContainText('Donnez un nom à chaque mesure.');
  await qualify.getByLabel('Nom pour debit').fill('Débit');
  await qualify.getByLabel('Unité de debit').fill('L/min');
  await expect(result).toContainText(/Débit 3,25\sL\/min/);
  await qualify.getByLabel('Nom de ce modèle').fill('Sonde de réserve');
  await shot('complet');
  await qualify.getByRole('button', { name: "C'est bon" }).click();

  // Un appareil comme les autres, sans commandes ni clé de carte.
  await expect(page.getByRole('heading', { name: 'Réserve' })).toBeVisible();
  await expect(page.getByText('Silencieux', { exact: true })).toBeVisible();
  const actions = page.getByRole('button', { name: 'Autres actions', exact: true });
  await actions.click();
  await expect(page.getByRole('button', { name: 'Voir ses messages' })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Changer la clé' })).toHaveCount(0);
  await shot('appareil');
  await page.getByRole('button', { name: 'Silence avant alerte' }).click();
  const silence = page.getByRole('dialog', { name: 'Silence de Réserve' });
  await silence.getByLabel('Silencieux après').selectOption({ label: '2 jours' });
  await silence.getByRole('button', { name: 'Enregistrer' }).click();
  await expect(silence).toBeHidden();

  // Sa règle se reprend ; ce qu'on en avait dit y est encore.
  await actions.click();
  await page.getByRole('button', { name: 'Ce que veulent dire ses valeurs' }).click();
  const again = page.getByRole('dialog', { name: 'Les valeurs de Réserve' });
  await expect(again.getByLabel('Nom pour debit')).toHaveValue('Débit');
  await again.getByRole('button', { name: 'Annuler' }).click();
  await page.goto('/devices');
  await expect(page.getByRole('region', { name: 'Liste des appareils' })).toContainText('Réserve');
  await expect(page.getByRole('tab', { name: 'À qualifier' })).toHaveCount(0);
});
