import { expect, test } from '@playwright/test';
import { intakeWebPort } from '../playwright.config';
import { addThing, choose, signUp, startLorawan } from './kiwibi';

test('un serveur LoRaWAN se relie une fois et ses capteurs arrivent seuls', async ({ page }, info) => {
  test.slow();
  const shot = async (name: string) => {
    if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/lorawan-${name}-${info.project.name}.png` });
  };
  const user = await signUp(page);
  await user.addPlace('Entrepôt');
  await page.goto('/devices');
  await addThing(page, 'Un serveur LoRaWAN');
  const add = page.getByRole('dialog', { name: 'Relier un serveur LoRaWAN' });
  await expect(add.getByLabel('Son nom')).toHaveValue('Serveur LoRaWAN');
  await add.getByLabel('Son nom').fill('ThingPark');
  await add.getByRole('button', { name: 'Continuer' }).click();

  const access = page.getByRole('dialog', { name: 'ThingPark' });
  await expect(access.getByLabel('Adresse')).toHaveValue('https://capteurs.example/v1/messages');
  await expect(access.getByLabel('Valeur')).toHaveValue(/^Basic [A-Za-z0-9+/=]+$/);
  await shot('chirpstack');
  await access.getByRole('button', { name: 'Actility' }).click();
  await expect(access).toContainText('Strict Mode');
  const given = (await access.getByLabel('Valeur').inputValue()).slice(6);
  await shot('actility');
  await access.getByRole('button', { name: 'The Things Stack' }).click();
  const [name, password] = [await access.getByLabel("Nom d'utilisateur").inputValue(), await access.getByLabel('Mot de passe').inputValue()];
  expect(Buffer.from(given, 'base64').toString()).toBe(`${name}:${password}`);

  const stop = startLorawan(name, password, 'actility');
  try {
    await expect(access.getByRole('status')).toContainText('Premier envoi reçu', { timeout: 20_000 });
    await shot('recu');
    await access.getByRole('button', { name: 'Voir ses capteurs' }).click();
    const ready = page.getByRole('region', { name: 'Messages à lire' });
    await expect(ready.getByRole('listitem')).toHaveCount(3, { timeout: 15_000 });
    const quay = ready.getByRole('listitem').filter({ hasText: 'Quai de chargement' });
    await expect(quay).toContainText('par ThingPark · A84041B5D1E20003');
    await shot('a-qualifier');

    // Il n'a pas d'accès à lui : ni mot de passe, ni exemple. On l'ignore plutôt que de le supprimer.
    await quay.getByRole('button', { name: 'Autres actions pour Quai de chargement' }).click();
    await expect(page.getByRole('button', { name: /Changer le mot de passe|Coller un exemple/ })).toHaveCount(0);
    await page.keyboard.press('Escape');
    await choose(quay, 'Ignorer Quai de chargement');
    await expect(quay).toContainText('Ignoré');
    await expect(quay.getByRole('button', { name: 'Qualifier' })).toHaveCount(0);

    await ready.getByRole('button', { name: 'Qualifier Chambre froide 1' }).click();
    const qualify = page.getByRole('dialog', { name: 'Qualifier Chambre froide 1' });
    await expect(qualify.getByLabel('Ce que veut dire temperature')).toHaveValue('m:temperature');
    await qualify.getByLabel('Nom de ce modèle').fill('Sonde froide');
    await qualify.getByRole('button', { name: "C'est bon" }).click();
    await expect(page.getByRole('heading', { name: 'Chambre froide 1', level: 1 })).toBeVisible();
    await expect(page.getByText('Relié par ThingPark, sous le numéro A84041B5D1E20001')).toBeVisible();
    await expect(page.getByText(/°C/).first()).toBeVisible({ timeout: 15_000 });
    await shot('capteur');
  } finally {
    stop();
  }

  // Le serveur est un appareil : on y change son mot de passe, et rien ne s'y mesure.
  await page.goto('/devices');
  await page.getByRole('link', { name: 'ThingPark' }).first().click();
  await expect(page.getByRole('heading', { name: 'ThingPark', level: 1 })).toBeVisible();
  await expect(page.getByRole('tab', { name: 'Mesures' })).toHaveCount(0);
  await shot('serveur');
  await choose(page.locator('main'), 'Changer le mot de passe');
  await page.getByRole('dialog').getByRole('button', { name: 'Changer le mot de passe' }).click();
  await expect(access.getByRole('status')).toContainText('Kiwibi attend son premier envoi');
  await access.getByRole('button', { name: 'Terminé' }).click();
  await expect(access).toBeHidden();
});

test("un appareil qui n'a qu'un champ « adresse » envoie par une adresse avec clé", async ({ page, request }, info) => {
  test.slow();
  const shot = async (name: string) => {
    if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/cle-${name}-${info.project.name}.png` });
  };
  const call = (address: string, values: string) => request.get(`http://127.0.0.1:${intakeWebPort}${new URL(address).pathname}${values}`);
  const user = await signUp(page);
  await user.addPlace('Atelier');
  await page.goto('/devices');
  await addThing(page, 'Un capteur du commerce');
  const add = page.getByRole('dialog', { name: 'Ajouter un capteur du commerce' });
  await add.getByLabel('Son nom').fill('Shelly');
  await add.getByRole('button', { name: 'Ajouter', exact: true }).click();
  const access = page.getByRole('dialog', { name: 'Shelly' });
  await access.getByRole('button', { name: 'Adresse web (HTTPS)' }).click();
  await access.getByText("Il ne demande qu'une adresse ?").click();
  await access.getByRole('button', { name: "Créer l'adresse" }).scrollIntoViewIfNeeded();
  await shot('avant');
  await access.getByRole('button', { name: "Créer l'adresse" }).click();
  await expect(access.getByLabel('Adresse avec clé')).toHaveValue(/^https:\/\/capteurs\.example\/v1\/k\/[a-z2-9]{24}$/);
  const first = await access.getByLabel('Adresse avec clé').inputValue();
  await access.getByText('Exemple pour un Shelly Plus H&T').click();
  await expect(access.getByLabel('À recopier').last()).toHaveValue(`${first}?hum=\${ev.rh}&temp=\${status["temperature:0"].tC}`);
  // Sur téléphone, rien ne dépasse de la fenêtre.
  expect(await access.locator('.modal-body').evaluate((body) => body.scrollWidth - body.clientWidth)).toBe(0);
  await access.getByLabel('Adresse avec clé').scrollIntoViewIfNeeded();
  await shot('adresse');
  expect((await call(first, '?hum=48&temp=21.4')).status()).toBe(202);
  await expect(access.getByRole('status').filter({ hasText: 'Premier message reçu' })).toBeVisible({ timeout: 15_000 });
  await access.getByRole('button', { name: 'Voir ses messages' }).click();
  await page.getByRole('dialog', { name: 'Messages de Shelly' }).getByRole('button', { name: 'Fermer' }).last().click();
  await page.getByRole('button', { name: 'Qualifier Shelly' }).click();
  const qualify = page.getByRole('dialog', { name: 'Qualifier Shelly' });
  await expect(qualify.getByLabel('Ce que veut dire temp')).toHaveValue('m:temperature');
  await qualify.getByRole('button', { name: "C'est bon" }).click();
  await expect(page.getByRole('heading', { name: 'Shelly', level: 1 })).toBeVisible();

  // Devenu un appareil : l'adresse se change, puis se retire.
  await choose(page.locator('main'), 'Adresse avec clé');
  const dialog = page.getByRole('dialog', { name: 'Adresse avec clé de Shelly' });
  await expect(dialog).toContainText('est en service');
  await expect(dialog.getByRole('button', { name: "Retirer l'adresse" })).toBeInViewport({ ratio: 1 });
  await shot('en-service');
  await dialog.getByRole('button', { name: "Changer l'adresse" }).click();
  await expect(dialog.getByLabel('Adresse avec clé')).not.toHaveValue(first);
  const second = await dialog.getByLabel('Adresse avec clé').inputValue();
  expect([(await call(first, '?temp=1')).status(), (await call(second, '?temp=22')).status()]).toEqual([401, 202]);
  await dialog.getByRole('button', { name: 'Terminé' }).click();
  await expect(dialog).toBeHidden();
  await choose(page.locator('main'), 'Adresse avec clé');
  await dialog.getByRole('button', { name: "Retirer l'adresse" }).click();
  await expect(dialog.getByRole('button', { name: "Créer l'adresse" })).toBeVisible();
  expect((await call(second, '?temp=1')).status()).toBe(401);
});

test("un capteur envoie aussi à une adresse web, avec l'heure de sa mesure", async ({ page, request }, info) => {
  test.slow();
  const user = await signUp(page);
  await user.addPlace('Atelier');
  await page.goto('/devices');
  await addThing(page, 'Un capteur du commerce');
  const add = page.getByRole('dialog', { name: 'Ajouter un capteur du commerce' });
  await add.getByLabel('Son nom').fill('Four');
  await add.getByRole('button', { name: 'Ajouter', exact: true }).click();
  const access = page.getByRole('dialog', { name: 'Four' });
  const [name, password] = [await access.getByLabel("Nom d'utilisateur").inputValue(), await access.getByLabel('Mot de passe').inputValue()];
  await access.getByRole('button', { name: 'Adresse web (HTTPS)' }).click();
  await expect(access.getByLabel('Serveur')).toHaveCount(0);
  await expect(access.getByLabel('Adresse', { exact: true })).toHaveValue('https://capteurs.example/v1/messages');
  await access.getByText('Essayer depuis un ordinateur').click();
  await expect(access.getByLabel('À recopier')).toHaveValue(`curl -u ${name}:${password} -d 21.5 https://capteurs.example/v1/messages`);
  if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/https-acces-${info.project.name}.png` });

  const sent = await request.post(`http://127.0.0.1:${intakeWebPort}/v1/messages/four`, {
    headers: { Authorization: `Basic ${Buffer.from(`${name}:${password}`).toString('base64')}` },
    data: { temp: 82, pris: new Date(Date.now() - 3_600_000).toISOString() },
  });
  expect(sent.status()).toBe(202);
  await expect(access.getByRole('status')).toContainText('Premier message reçu', { timeout: 15_000 });
  await access.getByRole('button', { name: 'Voir ses messages' }).click();
  await page.getByRole('dialog', { name: 'Messages de Four' }).getByRole('button', { name: 'Fermer' }).last().click();
  await page.getByRole('button', { name: 'Qualifier Four' }).click();
  const qualify = page.getByRole('dialog', { name: 'Qualifier Four' });
  await qualify.getByText('Valeurs laissées de côté').click();
  await qualify.getByLabel('Ce que veut dire temp').selectOption('m:temperature');
  await qualify.getByLabel('Ce que veut dire pris').selectOption('moment');
  await expect(qualify.getByRole('region', { name: 'Ce que cela donnerait' })).toContainText('82');
  await qualify.getByRole('button', { name: "C'est bon" }).click();
  await expect(page.getByRole('heading', { name: 'Four', level: 1 })).toBeVisible();
});
