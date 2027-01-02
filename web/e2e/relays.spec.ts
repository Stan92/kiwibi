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
    // Ce serveur n'annonce pas de modèle : ils envoient les mêmes valeurs, cela suffit.
    const alike = page.getByRole('region', { name: '3 capteurs se ressemblent' });
    await expect(alike).toBeVisible({ timeout: 15_000 });
    await alike.getByRole('button', { name: 'Voir la liste' }).click();
    const ready = page.locator('kiwibi-sensors');
    await expect(ready.getByRole('listitem')).toHaveCount(3);
    const quay = ready.getByRole('listitem').filter({ hasText: 'Quai de chargement' });
    await expect(quay).toContainText('par ThingPark · A84041B5D1E20003');
    await shot('a-qualifier');

    // Il n'a pas d'accès à lui : ni mot de passe, ni exemple. On l'ignore plutôt que de le supprimer.
    await quay.getByRole('button', { name: 'Autres actions pour Quai de chargement' }).click();
    await expect(page.getByRole('button', { name: /Changer le mot de passe|Coller un exemple/ })).toHaveCount(0);
    await page.keyboard.press('Escape');
    await choose(quay, 'Ignorer Quai de chargement');
    await expect(quay).toContainText('Ignoré');
    await expect(page.getByRole('region', { name: '2 capteurs se ressemblent' })).toBeVisible();
    await page.getByRole('region', { name: '2 capteurs se ressemblent' }).getByRole('button', { name: /la liste/ }).click();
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

test("des capteurs du même modèle se qualifient en une fois, et les suivants d'un geste ou tout seuls", async ({ page, request }, info) => {
  test.slow();
  const shot = async (name: string) => {
    if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/groupe-${name}-${info.project.name}.png` });
  };
  const fits = async () => expect(await page.locator('.modal-body').evaluate((body) => body.scrollWidth - body.clientWidth)).toBe(0);
  const user = await signUp(page);
  await user.addPlace('Entrepôt');
  await page.goto('/devices');
  await addThing(page, 'Un serveur LoRaWAN');
  await page.getByRole('dialog', { name: 'Relier un serveur LoRaWAN' }).getByLabel('Son nom').fill('ChirpStack');
  await page.getByRole('button', { name: 'Continuer' }).click();
  const access = page.getByRole('dialog', { name: 'ChirpStack' });
  const authorization = await access.getByLabel('Valeur').inputValue();
  const send = async (number: number, name: string, probe = 327.67) => {
    const sent = await request.post(`http://127.0.0.1:${intakeWebPort}/v1/messages?event=up`, {
      headers: { Authorization: authorization },
      data: {
        deduplicationId: crypto.randomUUID(), time: new Date().toISOString(), fCnt: 1, fPort: 2, data: 'AWcBDQ==',
        deviceInfo: { deviceProfileName: 'Dragino LHT52', deviceName: name, devEui: `a8404100000000${String(number).padStart(2, '0')}` },
        object: { TempC_SHT: 10 + number, Hum_SHT: 40 + number, TempC_DS: probe, Bat_mV: 2980 },
      },
    });
    expect(sent.status()).toBe(202);
  };
  for (let n = 1; n <= 12; n++) await send(n, `Chambre ${String(n).padStart(2, '0')}`, n === 3 ? -18.5 : undefined);
  await expect(access.getByRole('status')).toContainText('Premier envoi reçu', { timeout: 20_000 });
  await access.getByRole('button', { name: 'Voir ses capteurs' }).click();
  const group = page.getByRole('region', { name: '12 capteurs se ressemblent' });
  await expect(group).toContainText('Dragino LHT52 · par ChirpStack', { timeout: 15_000 });
  await expect(group).toContainText('et 8 autres');
  await shot('liste');

  await group.getByRole('button', { name: 'Qualifier les 12 ensemble' }).click();
  const dialog = page.getByRole('dialog', { name: 'Qualifier 12 capteurs' });
  await expect(dialog.getByLabel('Ce que veut dire TempC_SHT')).toHaveValue('m:temperature');
  await expect(dialog.getByLabel('Nom de ce modèle')).toHaveValue('Dragino LHT52');
  await fits();
  await shot('valeurs');
  await dialog.getByRole('button', { name: 'Continuer' }).click();
  // Celui qui a une sonde en plus est en tête, décoché, avec la raison.
  await expect(dialog.getByRole('status').first()).toHaveText('11 capteurs choisis sur 12');
  const odd = dialog.getByRole('listitem').first();
  await expect(odd).toContainText('Chambre 03');
  await expect(odd).toContainText('TempC_DS (-18.5)');
  await expect(odd.getByRole('checkbox')).not.toBeChecked();
  await fits();
  await shot('verifier');
  await dialog.getByRole('button', { name: 'Modifier Chambre 01' }).click();
  await dialog.getByLabel('Son nom').fill('Quai nord');
  await dialog.getByLabel('Son nom').press('Tab');
  await dialog.getByLabel('Chercher un capteur').fill('12');
  await expect(dialog.getByRole('listitem').filter({ has: page.getByRole('checkbox') })).toHaveCount(1);
  await dialog.getByRole('checkbox', { name: /Chambre 12/ }).uncheck();
  // Revenir aux valeurs ne perd rien.
  await dialog.getByRole('button', { name: 'Retour' }).click();
  await dialog.getByRole('button', { name: 'Continuer' }).click();
  await dialog.getByRole('button', { name: 'Enregistrer 10 capteurs' }).click();
  const done = page.getByRole('dialog', { name: "C'est prêt" });
  await expect(done).toContainText('10 capteurs sont prêts.');
  await expect(done).toContainText('Il en reste 2 à qualifier.');
  await shot('pret');
  await done.getByRole('button', { name: 'Terminé' }).click();
  await expect(done).toBeHidden();

  // Le même modèle, sans rien de plus : « Accepter » suffit.
  const list = page.locator('kiwibi-sensors');
  await expect(list.getByRole('listitem')).toHaveCount(2, { timeout: 15_000 });
  await list.getByRole('button', { name: 'Accepter Chambre 12' }).click();
  await expect(list.getByRole('listitem')).toHaveCount(1, { timeout: 15_000 });
  await expect(list.getByRole('button', { name: 'Qualifier Chambre 03' })).toBeVisible();
  await send(13, 'Chambre 13');
  await expect(list.getByRole('button', { name: 'Accepter Chambre 13' })).toBeVisible({ timeout: 20_000 });
  await shot('accepter');

  // Les prochains, tout seuls : celui qui attendait entre aussitôt.
  await list.getByRole('button', { name: 'Laisser entrer seuls les prochains…' }).click();
  const newcomers = page.getByRole('dialog', { name: 'Nouveaux capteurs' });
  await newcomers.getByRole('switch', { name: 'Qualifier tout seuls les prochains « Dragino LHT52 »' }).check();
  await expect(newcomers).toContainText('Vous serez prévenu de chaque ajout.');
  await shot('seuls');
  await newcomers.getByRole('button', { name: 'Terminé' }).click();
  await expect(newcomers).toBeHidden();
  await expect(list.getByText('Chambre 13')).toHaveCount(0, { timeout: 20_000 });

  // Corriger plus tard : pour lui seul, ou pour tous ceux restés pareils.
  await page.getByRole('tab', { name: 'Liste' }).click();
  await page.getByRole('searchbox', { name: 'Rechercher' }).fill('Quai');
  await page.getByRole('link', { name: 'Quai nord' }).first().click();
  await expect(page.getByRole('heading', { name: 'Quai nord', level: 1 })).toBeVisible();
  await choose(page.locator('main'), 'Ce que veulent dire ses valeurs');
  const fix = page.getByRole('dialog', { name: 'Les valeurs de Quai nord' });
  await fix.getByRole('group', { name: 'Hum_SHT' }).getByText('Corriger').click();
  await fix.getByRole('group', { name: 'Hum_SHT' }).getByLabel('Ajouter').fill('-3');
  await fix.getByLabel('Tous les « Dragino LHT52 »').check();
  await expect(fix).toContainText('Les 11 autres qui ont ces réglages.');
  await fits();
  await shot('corriger');
  await fix.getByRole('button', { name: 'Corriger les 12 capteurs' }).click();
  await expect(fix).toBeHidden({ timeout: 15_000 });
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
