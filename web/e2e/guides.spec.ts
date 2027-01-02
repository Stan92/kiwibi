import { Page, expect, test } from '@playwright/test';
import { intakeWebPort } from '../playwright.config';
import { signUp, startLorawan, startPlug, startZigbee } from './kiwibi';

const shots = (page: Page, project: string) => async (name: string) => {
  if (!process.env['SHOTS']) return;
  await page.waitForTimeout(300); // la fin des transitions
  await page.screenshot({ path: `${process.env['SHOTS']}/aide-${name}-${project}.png`, fullPage: true });
};

test("le guide Zigbee mène de l'antenne au premier appareil", async ({ page }, info) => {
  const shot = shots(page, info.project.name);
  const user = await signUp(page);
  await user.addPlace('Maison');
  await page.goto('/devices');
  await page.getByRole('button', { name: 'Ajouter', exact: true }).click();
  await page.getByRole('dialog').getByRole('link', { name: 'Comment installer mon matériel ?' }).click();
  await expect(page.getByRole('dialog')).toBeHidden();
  await expect(page).toHaveURL(/\/help$/);

  await shot('liste');
  await page.getByRole('searchbox', { name: 'Rechercher' }).fill('trottinette');
  await expect(page.getByRole('heading', { name: 'Nous ne connaissons pas cet appareil' })).toBeVisible();
  await page.getByRole('searchbox', { name: 'Rechercher' }).fill('lumiere hue');
  await expect(page.getByRole('link', { name: 'Tablette au mur' })).toBeHidden();
  await page.getByRole('link', { name: 'Ampoule, prise ou capteur Zigbee' }).click();

  await expect(page.getByRole('img', { name: "L'ampoule parle par radio à l'antenne" })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Commencer' })).toBeHidden();
  await page.getByRole('button', { name: /^Non/ }).click();
  await page.getByLabel('Une antenne Zigbee USB').check();
  await shot('depart');
  await page.getByRole('link', { name: 'Commencer' }).click();
  for (const [index, name] of ['Préparer le petit ordinateur', 'Lui parler, et installer Docker', "Brancher l'antenne", 'Installer Zigbee2MQTT'].entries()) {
    await expect(page.getByRole('heading', { name, exact: true })).toBeFocused();
    await expect(page.getByText(`Étape ${index + 1} sur 6`)).toBeVisible();
    await shot(`etape-${index + 1}`);
    await page.getByRole('link', { name: "C'est fait, suivant" }).click();
  }

  // Le texte n'est montré qu'une fois : tout ce qu'il faut pour s'en servir est dans la même fenêtre.
  await shot('etape-5');
  await page.getByRole('button', { name: 'Préparer la liaison' }).click();
  const link = page.getByRole('dialog', { name: 'Relier Zigbee2MQTT' });
  await link.getByRole('button', { name: 'Continuer' }).click();
  const access = page.getByRole('dialog', { name: 'Zigbee2MQTT' });
  await expect(access.getByLabel('Votre texte')).toHaveValue(/^mqtt:\n {2}server: mqtts:/);
  await expect(access.getByLabel('À recopier', { exact: true })).toHaveValue('cd ~/zigbee && nano data/configuration.yaml');
  await shot('texte');
  await access.getByRole('button', { name: 'Plus tard' }).click();
  await expect(page.getByText("« Zigbee2MQTT » n'est pas connecté.")).toBeVisible();

  // Parti, puis revenu : le guide reprend où il en était.
  await page.goto('/help/zigbee?way=none');
  await page.getByRole('link', { name: "Reprendre à l'étape 5" }).click();
  await page.getByText('Ça ne marche pas ?').click();
  await expect(page.getByText('docker compose logs --tail 30')).toBeVisible();
  await page.goBack();
  await expect(page.getByRole('link', { name: 'Recommencer' })).toBeVisible();
  await page.goto('/help/zigbee?way=none&step=6');
  await expect(page.getByRole('heading', { name: 'Ajouter votre premier appareil' })).toBeVisible();
  await shot('etape-6');
});

test('qui a déjà Zigbee2MQTT le relie en deux étapes', async ({ page }, info) => {
  test.slow();
  const shot = shots(page, info.project.name);
  const user = await signUp(page);
  await user.addPlace('Maison');
  await page.goto('/help/zigbee');
  await page.getByText('Je ne sais pas').click();
  await expect(page.getByText("Ce n'est pas Zigbee2MQTT.")).toBeVisible();
  await page.getByRole('button', { name: /^Oui, avec Home Assistant/ }).click();
  await page.getByRole('link', { name: 'Commencer' }).click();
  await shot('home-assistant');
  await page.goto('/help/zigbee?way=alone&step=1');
  await page.getByRole('button', { name: 'Préparer la liaison' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Continuer' }).click();
  const access = page.getByRole('dialog', { name: 'Zigbee2MQTT' });
  // Le guide sait déjà quelle est son installation : la question n'est pas reposée.
  const settings = await access.getByLabel('À recopier').inputValue();
  await expect(access.getByRole('button', { name: 'Avec Home Assistant' })).toBeHidden();
  const stop = startZigbee(settings.match(/user: (.+)/)![1], settings.match(/password: (.+)/)![1]);
  try {
    await expect(access.getByRole('button', { name: /^Ajouter \d+ appareils$/ })).toBeVisible({ timeout: 30_000 });
    await access.getByRole('button', { name: 'Plus tard' }).click();
    await expect(page.getByText('« Zigbee2MQTT » est relié à Kiwibi.')).toBeVisible();
    await page.getByRole('link', { name: "C'est fait, suivant" }).click();
    await expect(page.getByText('appareils à ajouter depuis « Zigbee2MQTT »')).toBeVisible();
    await shot('choisir');
    await page.getByRole('button', { name: 'Choisir', exact: true }).click();
    await page.getByRole('dialog').getByRole('button', { name: /^Ajouter \d+ appareils$/ }).click();
    await expect(page.getByText('Tous les appareils de « Zigbee2MQTT » sont dans Kiwibi.')).toBeVisible({ timeout: 15_000 });
    await page.getByRole('button', { name: 'Terminé' }).click();
    await expect(page).toHaveURL(/\/devices/);
  } finally {
    stop();
  }
});

test("le guide d'une prise va de son accès à l'interrupteur, sans le quitter", async ({ page }, info) => {
  test.slow();
  page.setDefaultTimeout(15_000); // un libellé changé se voit tout de suite
  const shot = shots(page, info.project.name);
  const user = await signUp(page);
  await user.addPlace('Maison');
  await page.goto('/help/plug');
  await page.getByRole('button', { name: /^Une Shelly/ }).click();
  await shot('prise-depart');
  await page.getByRole('link', { name: 'Commencer' }).click();
  await expect(page.getByRole('heading', { name: 'La mettre sur votre Wi-Fi' })).toBeFocused();
  await shot('prise-wifi');
  const next = page.getByRole('link', { name: "C'est fait, suivant" });
  await next.click();
  await shot('prise-acces');
  await page.getByRole('button', { name: 'Créer son accès' }).click();
  const add = page.getByRole('dialog', { name: 'Ajouter un capteur du commerce' });
  await add.getByLabel('Son nom').fill('Prise du bureau');
  await add.getByRole('button', { name: 'Ajouter', exact: true }).click();

  // L'étape suivante s'ouvre seule, avec les valeurs ; une Shelly prend le serveur et le port dans un seul champ.
  await expect(page.getByRole('heading', { name: 'Recopier les réglages dans la prise' })).toBeFocused();
  await expect(page.getByLabel('Serveur et port')).toHaveValue(/^[^:]+:\d+$/);
  await expect(page.getByText('Kiwibi attend son premier message…')).toBeVisible();
  await shot('prise-valeurs');

  // Page rechargée : le mot de passe n'est plus là, et le guide en propose un autre.
  await page.reload();
  await expect(page.getByLabel('Mot de passe')).toBeHidden();
  await page.getByRole('button', { name: 'En créer un autre' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Changer le mot de passe' }).click();
  const stop = startPlug(await page.getByLabel("Nom d'utilisateur").inputValue(), await page.getByLabel('Mot de passe').inputValue());
  try {
    await expect(page.getByText('Premier message reçu')).toBeVisible({ timeout: 20_000 });
    await next.click();
    await expect(page.getByText('« Prise du bureau » a envoyé des messages.')).toBeVisible();
    await shot('prise-sens');
    await page.getByRole('button', { name: 'Qualifier', exact: true }).click();
    await page.getByRole('dialog', { name: 'Qualifier Prise du bureau' }).getByRole('button', { name: "C'est bon" }).click();
    await expect(page.getByRole('main').getByText('« Prise du bureau » est prêt.')).toBeVisible();
    await next.click();
    await page.getByRole('button', { name: 'Permettre de commander' }).click();
    await page.getByRole('dialog', { name: 'Commander depuis Kiwibi' }).getByRole('button', { name: 'Permettre' }).click();
    await expect(page.getByText('« Prise du bureau » se commande depuis Kiwibi.')).toBeVisible();
    await shot('prise-commander');
    await page.getByRole('button', { name: 'Terminé' }).click();
    await expect(page.getByRole('link', { name: 'Prise du bureau' }).first()).toBeVisible();
  } finally {
    stop();
  }
});

test('un guide à un seul chemin ne pose pas de question', async ({ page }, info) => {
  const shot = shots(page, info.project.name);
  const user = await signUp(page);
  await user.addPlace('Maison');
  await page.goto('/help');
  await page.getByRole('link', { name: 'Carte ESP32 avec Kiwibi' }).click();
  await shot('carte-depart');
  // Le film ne se charge qu'à la demande, et se lit par morceaux, comme Safari l'exige. Le navigateur des essais ne sait pas le décoder.
  await expect(page.locator('video')).toHaveCount(0);
  await page.getByRole('button', { name: /^Voir en vidéo/ }).click();
  await expect(page.locator('video')).toHaveAttribute('src', 'films/card-fr.mp4?ngsw-bypass');
  for (const code of ['zigbee', 'plug', 'sensor', 'card', 'machine', 'wall', 'camera', 'computer', 'lorawan', 'sensor-web'])
    for (const language of ['fr', 'en']) {
      const film = await page.request.get(`/films/${code}-${language}.mp4`, { headers: { Range: 'bytes=0-99' } });
      expect([film.status(), film.headers()['content-type']]).toEqual([206, 'video/mp4']);
    }
  await page.getByRole('link', { name: 'Commencer' }).click();
  await page.getByRole('link', { name: "C'est fait, suivant" }).click();
  await shot('carte-code');
  await page.getByRole('button', { name: 'Ajouter ma carte' }).click();
  await expect(page.getByRole('dialog', { name: 'Ajouter un appareil' })).toBeVisible();

  await page.goto('/help/wall');
  await shot('tablette-depart');
  await page.getByRole('link', { name: 'Commencer' }).click();
  await shot('tablette-ecran');
  await page.getByRole('link', { name: "C'est fait, suivant" }).click();
  await shot('tablette-relier');
  await page.goBack();
  await page.getByRole('link', { name: 'Ouvrir « Écrans muraux »' }).click();
  await expect(page).toHaveURL(/\/walls$/);

});

test('un capteur à une adresse web et un serveur LoRaWAN se relient depuis leur guide', async ({ page, request }, info) => {
  test.slow();
  page.setDefaultTimeout(15_000);
  const shot = shots(page, info.project.name);
  const user = await signUp(page);
  await user.addPlace('Serre');
  const next = page.getByRole('link', { name: "C'est fait, suivant" });
  await page.goto('/help/sensor');
  await expect(page.getByRole('button', { name: /^Voir en vidéo/ })).toHaveCount(0); // un film par chemin
  await page.getByRole('button', { name: /^À une adresse web/ }).click();
  await shot('capteur-depart');
  await page.getByRole('button', { name: /^Voir en vidéo/ }).click();
  await expect(page.locator('video')).toHaveAttribute('src', 'films/sensor-web-fr.mp4?ngsw-bypass');
  await page.getByRole('link', { name: 'Commencer' }).click();
  await page.getByRole('button', { name: 'Créer son accès' }).click();
  const add = page.getByRole('dialog', { name: 'Ajouter un capteur du commerce' });
  await add.getByLabel('Son nom').fill('Sonde');
  await add.getByRole('button', { name: 'Ajouter', exact: true }).click();
  await expect(page.getByRole('heading', { name: "Recopier l'adresse dans l'appareil" })).toBeFocused();
  await expect(page.getByLabel('Adresse', { exact: true })).toHaveValue('https://capteurs.example/v1/messages');
  await expect(page.getByLabel('Serveur')).toHaveCount(0);
  await shot('capteur-adresse');
  const [name, password] = [await page.getByLabel("Nom d'utilisateur").inputValue(), await page.getByLabel('Mot de passe').inputValue()];
  const sent = await request.post(`http://127.0.0.1:${intakeWebPort}/v1/messages`, {
    headers: { Authorization: `Basic ${Buffer.from(`${name}:${password}`).toString('base64')}` }, data: { temp: 21 },
  });
  expect(sent.status()).toBe(202);
  await expect(page.getByText('Premier message reçu')).toBeVisible();

  await page.goto('/help');
  await page.getByRole('link', { name: 'Capteurs LoRaWAN' }).click();
  await shot('lorawan-depart');
  await page.getByRole('link', { name: 'Commencer' }).click();
  await shot('lorawan-decodeur');
  await next.click();
  await shot('lorawan-relier');
  await page.getByRole('button', { name: 'Préparer la liaison' }).click();
  await page.getByRole('dialog', { name: 'Relier un serveur LoRaWAN' }).getByRole('button', { name: 'Continuer' }).click();
  const access = page.getByRole('dialog', { name: 'Serveur LoRaWAN' });
  const given = Buffer.from((await access.getByLabel('Valeur').inputValue()).slice(6), 'base64').toString().split(':');
  const stop = startLorawan(given[0], given[1], 'chirpstack');
  try {
    await expect(access.getByRole('status')).toContainText('Premier envoi reçu', { timeout: 20_000 });
    await access.getByRole('button', { name: 'Voir ses capteurs' }).click();
    await expect(page.getByRole('heading', { name: 'Dire ce que mesurent vos capteurs' })).toBeFocused();
    await shot('lorawan-capteurs');
    await page.getByRole('link', { name: 'Ouvrir « À qualifier »' }).click();
    await expect(page.getByRole('button', { name: 'Qualifier Chambre froide 1' })).toBeVisible({ timeout: 20_000 });
  } finally {
    stop();
  }
});

test('la caméra et le petit ordinateur ont leur guide, du matériel à la première photo', async ({ page }, info) => {
  const shot = shots(page, info.project.name);
  const user = await signUp(page);
  await user.addPlace('Maison');
  const next = page.getByRole('link', { name: "C'est fait, suivant" });
  const through = async (names: string[], from: string) => {
    for (const [index, name] of names.entries()) {
      await expect(page.getByRole('heading', { name, exact: true })).toBeVisible();
      await expect(page.getByText(`Étape ${index + 1} sur ${names.length}`)).toBeVisible();
      await shot(`${from}-${index + 1}`);
      if (index + 1 < names.length) await next.click();
    }
  };

  await page.goto('/help');
  await page.getByRole('link', { name: 'Petit ordinateur (Raspberry Pi)' }).click();
  await shot('pi-depart');
  await page.getByRole('link', { name: 'Commencer' }).click();
  await through(['Préparer le petit ordinateur', 'Lui parler, et installer Docker', 'Le garder en bonne santé'], 'pi');

  // Prêt, il mène au choix de ce que l'on relie.
  await page.getByRole('link', { name: 'Choisir ce que vous voulez relier' }).click();
  await expect(page).toHaveURL(/\/help$/);
  await page.getByRole('link', { name: 'Caméra IP', exact: false }).first().click();
  await page.getByText('Je ne sais pas').click();
  await expect(page.getByText("J'ai un Raspberry Pi, mais je ne connais pas Docker")).toBeVisible();
  await shot('camera-depart');
  await page.getByRole('button', { name: /^Non/ }).click();
  await expect(page.getByText('Un petit ordinateur', { exact: true })).toBeVisible();
  await page.getByRole('button', { name: /^Oui, avec Docker/ }).click();
  await expect(page.getByText('Un petit ordinateur', { exact: true })).toBeHidden();
  await page.getByRole('link', { name: 'Commencer' }).click();
  await through(['Préparer la caméra', 'Créer la caméra dans Kiwibi', 'Installer la passerelle', 'Prendre une première photo'], 'camera');
  await page.getByRole('button', { name: 'Terminé' }).click();
  await expect(page).toHaveURL(/\/devices/);
});
