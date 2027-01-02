import { execFileSync } from 'node:child_process';
import { createHash, randomBytes } from 'node:crypto';
import { Page, expect, test } from '@playwright/test';
import { adminSettings, kiwibiUrl } from '../playwright.config';
import { addKey, described, goTo, newEmail, password, plugIn, signUp, twoFactorCode, virtualAuthenticator } from './kiwibi';

// L'administration, sur son propre site.
test.use({ baseURL: adminSettings.urls });

/** Comme la commande lancée sur le serveur : le lien d'accès d'un exploitant. */
function link(email: string, name: string): string {
  const env = { ...process.env };
  for (const [setting, value] of Object.entries(adminSettings)) env[setting.replaceAll(':', '__')] = value;
  const output = execFileSync('dotnet', ['bin/Debug/net10.0/Kiwibi.Admin.dll', 'lien', email, name], { cwd: '../src/Kiwibi.Admin', env });
  return new URL(output.toString().trim().split('\n').at(-1)!.trim()).hash;
}

test('un exploitant ouvre son lien, règle sa double authentification et se reconnecte', async ({ page }) => {
  const email = newEmail();
  await page.goto(`/acces${link(email, 'Camille Test')}`);
  await expect(page.getByRole('heading', { name: 'Bonjour, Camille Test' })).toBeVisible();
  await page.getByLabel('Choisissez un mot de passe').fill(password);
  await page.getByLabel('Confirmation').fill(password);
  await page.getByRole('button', { name: 'Continuer' }).click();

  // La double authentification est obligatoire à la première connexion.
  await expect(page.getByRole('heading', { name: 'Double authentification' })).toBeVisible();
  const key = await page.getByLabel('Ou recopiez cette clé').inputValue();
  await page.getByLabel('Code à six chiffres').fill(twoFactorCode(key));
  await page.getByRole('button', { name: 'Activer' }).click();
  await expect(page.getByRole('heading', { name: 'Codes de secours' })).toBeVisible();
  await page.getByRole('button', { name: "J'ai gardé ces codes" }).click();

  await expect(page.getByRole('heading', { name: 'Tableau de bord' })).toBeVisible();
  // D'autres parcours écrivent au journal en même temps : on vérifie seulement qu'il se lit.
  await expect(page.getByRole('region', { name: 'Dernières actions' }).getByRole('row').nth(1)).toBeVisible();

  // Déconnexion, puis connexion avec le second code.
  await page.getByRole('button', { name: 'Mon profil' }).click();
  await page.getByRole('button', { name: 'Se déconnecter' }).click();
  await expect(page.getByRole('heading', { name: 'Connexion' })).toBeVisible();
  await page.getByLabel('Adresse e-mail').fill(email);
  await page.getByLabel('Mot de passe').fill(password);
  await page.getByRole('button', { name: 'Se connecter', exact: true }).click();
  // Un code d'une autre période : celui de l'activation ne sert pas deux fois.
  await page.getByLabel('Code de votre application').fill(twoFactorCode(key, Date.now() + 30_000));
  await page.getByRole('button', { name: 'Valider' }).click();
  await expect(page.getByRole('heading', { name: 'Tableau de bord' })).toBeVisible();
});

test('un exploitant ajoute une clé d\'accès et entre avec, sans second code', async ({ page, context, browserName }) => {
  test.skip(browserName !== 'chromium', 'authentificateur simulé par Chromium seulement');
  await virtualAuthenticator(await context.newCDPSession(page));
  await enter(page, 'Alex Clé');
  await page.goto('/account');
  const card = page.getByRole('region', { name: "Clés d'accès" });
  await card.getByRole('button', { name: "Ajouter une clé d'accès" }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Votre mot de passe').fill(password);
  await dialog.getByRole('button', { name: 'Continuer' }).click();
  await dialog.getByRole('button', { name: 'Créer la clé' }).click();
  await expect(dialog).toBeHidden();
  await expect(card.getByText(/jamais utilisée/)).toBeVisible();

  // Sans la proposition discrète du navigateur : l'authentificateur simulé l'accepte aussitôt, et l'on serait de retour
  // avant d'avoir vu la page de connexion.
  await page.evaluate(() => { PublicKeyCredential.isConditionalMediationAvailable = async () => false; });
  await page.getByRole('button', { name: 'Mon profil' }).click();
  await page.getByRole('button', { name: 'Se déconnecter' }).click();
  await expect(page.getByRole('heading', { name: 'Connexion' })).toBeVisible();
  await page.getByRole('button', { name: "Se connecter avec une clé d'accès" }).click();
  await expect(page.getByRole('heading', { name: 'Tableau de bord' })).toBeVisible();
});

/** Un exploitant neuf, entré par son lien : il est connecté. */
async function enter(page: Page, name: string): Promise<string> {
  const email = newEmail();
  await page.goto(`/acces${link(email, name)}`);
  await page.getByLabel('Choisissez un mot de passe').fill(password);
  await page.getByLabel('Confirmation').fill(password);
  await page.getByRole('button', { name: 'Continuer' }).click();
  await page.getByLabel('Code à six chiffres').fill(twoFactorCode(await page.getByLabel('Ou recopiez cette clé').inputValue()));
  await page.getByRole('button', { name: 'Activer' }).click();
  await page.getByRole('button', { name: "J'ai gardé ces codes" }).click();
  await expect(page.getByRole('heading', { name: 'Tableau de bord' })).toBeVisible();
  return email;
}

/** Fait de cet exploitant un super administrateur, directement dans la base des parcours. */
function promote(email: string): void {
  execFileSync('docker', ['exec', 'kiwibi-postgres', 'psql', '-U', 'kiwibi', '-d', 'kiwibi_e2e', '-c',
    `UPDATE admin."Operators" SET "Role" = 'SuperAdministrator' WHERE "Email" = '${email}'`]);
}

/** Ouvre un onglet de la fiche d'un compte (son nom est suivi d'un nombre). */
async function openTab(page: Page, name: string): Promise<void> {
  await page.getByRole('tab', { name: new RegExp(`^${name}`) }).click();
}

/** Depuis la liste des comptes : cherche celui de cette adresse, et ouvre sa fiche. */
async function openAccount(page: Page, email: string): Promise<void> {
  await page.getByLabel('Rechercher', { exact: true }).fill(email);
  await expect(page.getByRole('region', { name: 'Liste des comptes' }).getByRole('row')).toHaveCount(2);
  await page.getByRole('link', { name: 'Famille Durand' }).click();
  await expect(page.getByRole('region', { name: 'Le compte' })).toBeVisible();
}

test('un exploitant désactive puis réactive sa double authentification', async ({ page }) => {
  await enter(page, 'Dominique Test');

  await page.goto('/account');
  const card = page.getByRole('region', { name: 'Double authentification' });
  await card.getByRole('button', { name: 'Désactiver' }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Votre mot de passe').fill(password);
  await dialog.getByRole('button', { name: 'Désactiver' }).click();
  await expect(dialog).toBeHidden();
  await expect(card.getByText('Désactivée')).toBeVisible();
  await page.goto('/dashboard');
  await expect(page.getByText('Votre double authentification est désactivée.')).toBeVisible();

  await page.goto('/account');
  await card.getByRole('button', { name: 'Activer' }).click();
  const key = await dialog.getByLabel('Ou recopiez cette clé').inputValue();
  await dialog.getByLabel('Code à six chiffres').fill(twoFactorCode(key));
  await dialog.getByLabel('Votre mot de passe').fill(password);
  await dialog.getByRole('button', { name: 'Activer' }).click();
  await expect(page.getByRole('heading', { name: 'Codes de secours' })).toBeVisible();
  await page.getByRole('button', { name: "J'ai gardé ces codes" }).click();
  await expect(card.getByText('Activée')).toBeVisible();
});

test("la page d'un lien périmé ou faux le dit", async ({ page }) => {
  await page.goto('/acces#faux');
  await expect(page.getByRole('alert')).toContainText('expiré');
});

test("la fiche d'un compte client montre ses utilisateurs et ses appareils, sans leurs noms", async ({ page, browser }) => {
  const client = await browser.newPage({ baseURL: kiwibiUrl });
  const account = await signUp(client);
  const place = await account.addPlace('Chalet secret', { latitude: 45.75, longitude: 4.85 });
  const { deviceId } = await account.addDevice('Montre de la chambre', place.id);
  await client.close();

  await enter(page, 'Alix Test');
  await expect(page.locator('.kb-stats')).toContainText('Comptes');
  await goTo(page, 'Comptes clients');
  await openAccount(page, account.email);

  await expect(page.getByRole('heading', { name: 'Famille Durand', level: 1 })).toBeVisible();
  await expect(page.getByRole('region', { name: 'Utilisateurs' }).getByText(account.email)).toBeVisible();
  await openTab(page, 'Appareils');
  await expect(page.getByRole('region', { name: 'Appareils' }).getByText(deviceId)).toBeVisible();
  await expect(page).toHaveURL(/tab=devices/);
  // Jamais connectée : la même cause que celle vue par le client, sans le nom de l'appareil.
  await expect(page.getByRole('region', { name: 'Appareils' }).getByText('Jamais connectée').filter({ visible: true })).toBeVisible();
  await expect(page.getByRole('region', { name: 'Appareils' })).not.toContainText('Montre de la chambre');
  await openTab(page, 'Lieux');
  await expect(page.getByRole('region', { name: 'Lieux' }).getByText('45.75000, 4.85000')).toBeVisible();
  await expect(page.getByText('Chalet secret')).toHaveCount(0);
  await expect(page.getByText('Montre de la chambre')).toHaveCount(0);

  // L'ouverture de la fiche est au journal.
  await page.goto('/journal');
  await expect(page.getByRole('row', { name: /Fiche d'un compte ouverte/ }).first()).toBeVisible();
});

test("la fiche d'un compte montre la puce de sa carte et la marque de ses capteurs, le client non", async ({ page, browser }, info) => {
  test.slow();
  const client = await browser.newPage({ baseURL: kiwibiUrl });
  const account = await signUp(client);
  const device = await account.addDevice('Portes', (await account.addPlace('Maison')).id);
  const unplug = plugIn(device, '../tools/Kiwibi.Simulator/contrat-portes.json');
  try {
    await enter(page, 'Camille Test');
    await page.goto('/accounts');
    await openAccount(page, account.email);
    await openTab(page, 'Appareils');
    const devices = page.getByRole('region', { name: 'Appareils' });
    await expect(devices.getByText('ESP32-C6 rév. 0.2')).toBeVisible({ timeout: 40_000 });
    await expect(devices.getByText('compilé le 28 déc. 2026')).toBeVisible();
    await expect(devices.getByText('SONOFF SNZB-04P × 2')).toBeVisible();
    await expect(devices).not.toContainText('Salon');
    if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/admin-materiel-${info.project.name}.png`, fullPage: true });

    await client.goto(`/devices/${device.deviceId}`);
    await described(client);
    await expect(client.locator('body')).not.toContainText(/ESP32-C6|SNZB-04P/);
  } finally {
    unplug();
    await client.close();
  }
});

test('un compte suspendu voit sa carte coupée, puis la retrouve une fois rétabli, sans recharger la fiche', async ({ page, browser }) => {
  test.slow();
  const client = await browser.newPage({ baseURL: kiwibiUrl });
  const account = await signUp(client);
  const device = await account.addDevice('Sonde', (await account.addPlace('Maison')).id);
  await client.close();
  const unplug = plugIn(device);
  try {
    await enter(page, 'Sacha Test');
    await page.goto('/accounts');
    await openAccount(page, account.email);
    await openTab(page, 'Appareils');
    const devices = page.getByRole('region', { name: 'Appareils' });
    // La fiche suit seule : Kiwibi annonce chaque changement à l'administration. Une carte simulée met parfois
    // plus de 20 s à démarrer quand toute la série tourne.
    await expect(devices.getByText('En ligne')).toBeVisible({ timeout: 40_000 });

    await page.getByRole('button', { name: 'Suspendre' }).click();
    const dialog = page.getByRole('dialog');
    await dialog.getByLabel('Motif').fill('Essai de suspension');
    await dialog.getByRole('button', { name: 'Suspendre' }).click();
    await expect(dialog).toBeHidden();
    // Kiwibi l'exécute dans les secondes qui suivent : la fiche le montre seule.
    await expect(page.getByRole('region', { name: 'Le compte' }).getByText(/Suspendu depuis/)).toBeVisible({ timeout: 15_000 });
    await expect(devices.getByText('Hors ligne')).toBeVisible();
    await openTab(page, 'Demandes');
    await expect(page.getByRole('region', { name: 'Demandes' }).getByText('Essai de suspension')).toBeVisible();
    await openTab(page, 'Appareils');

    await page.getByRole('button', { name: 'Rétablir' }).click();
    await page.getByRole('dialog').getByRole('button', { name: 'Rétablir' }).click();
    await expect(page.getByRole('region', { name: 'Le compte' }).getByText('Actif')).toBeVisible({ timeout: 15_000 });
    // La carte se reconnecte d'elle-même, avec la même clé.
    await expect(devices.getByText('En ligne')).toBeVisible({ timeout: 45_000 });
  } finally {
    unplug();
  }
});

test('la carte montre les lieux des clients sans leur nom, et mène à leur compte', async ({ page, browser }) => {
  // Une position tirée au hasard : la base des essais garde les lieux des fois précédentes.
  const at = { latitude: Math.round((Math.random() * 80 - 40) * 1e5) / 1e5, longitude: Math.round((Math.random() * 340 - 170) * 1e5) / 1e5 };
  const client = await browser.newPage({ baseURL: kiwibiUrl });
  const account = await signUp(client);
  const place = await account.addPlace('Chalet secret', at);
  await account.addDevice('Montre de la chambre', place.id);
  await account.addPlace('Grenier sans adresse');
  await client.close();

  await enter(page, 'Alix Test');
  await goTo(page, 'Carte');
  await expect(page.getByRole('region', { name: 'Carte des lieux' })).toContainText(/lieux? placés? sur \d+/);

  await goTo(page, 'Comptes clients');
  await openAccount(page, account.email);
  await openTab(page, 'Lieux');
  await page.getByRole('link', { name: 'Voir sur la carte : lieu 1' }).click();
  await expect(page).toHaveURL(/\/map\?account=.+&place=1/);
  const bubble = page.locator('.leaflet-popup');
  await expect(bubble).toContainText('Lieu 1 · 1 appareil');
  await expect(bubble).toContainText('Actif');
  await expect(page.getByText('Chalet secret')).toHaveCount(0);
  await expect(page.getByText('Grenier sans adresse')).toHaveCount(0);

  await bubble.getByRole('link', { name: 'Ouvrir le compte' }).click();
  await expect(page.getByRole('heading', { name: 'Famille Durand', level: 1 })).toBeVisible();
});

test('le catalogue se tient depuis l’administration', async ({ page }) => {
  const code = `bruit_${Date.now().toString(36)}${Math.floor(Math.random() * 1e6)}`;
  await enter(page, 'Alix Test');
  await goTo(page, 'Catalogue');
  await expect(page.getByRole('tab', { name: /^Mesures/ })).toHaveAttribute('aria-selected', 'true');

  // Une mesure : ajoutée, renommée, puis retirée.
  await page.getByRole('button', { name: 'Ajouter une mesure' }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Code').fill(code);
  await dialog.getByLabel('Nom', { exact: true }).fill('Niveau de bruit');
  await dialog.getByLabel('Nom en anglais').fill('Noise level');
  await dialog.getByLabel('Unité').fill('dB');
  await dialog.getByLabel('Maximum').fill('140');
  await dialog.getByRole('button', { name: 'Ajouter' }).click();
  await expect(dialog).toBeHidden();
  await page.getByLabel('Rechercher', { exact: true }).fill(code);
  const list = page.getByRole('region', { name: 'Liste des mesures' });
  await expect(list.getByRole('row', { name: new RegExp(code) })).toContainText('dB · 0 décimale · de … à 140');
  await expect(list.getByRole('row', { name: new RegExp(code) })).toContainText('Noise level');

  await list.getByRole('button', { name: `Modifier ${code}` }).click();
  await expect(dialog.getByLabel('Code')).toBeDisabled();
  await expect(dialog.getByLabel('Nom en anglais')).toHaveValue('Noise level');
  await dialog.getByLabel('Nom', { exact: true }).fill('Bruit ambiant');
  await dialog.getByRole('button', { name: 'Enregistrer' }).click();
  await expect(list.getByRole('row', { name: new RegExp(code) })).toContainText('Bruit ambiant');

  await list.getByRole('button', { name: `Retirer ${code}` }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Retirer' }).click();
  await expect(list.getByText('Aucune mesure ne correspond.')).toBeVisible();

  // Un ordre à choix.
  await page.getByRole('tab', { name: /^Ordres/ }).click();
  await expect(page).toHaveURL(/tab=orders/);
  await page.getByRole('button', { name: 'Ajouter un ordre' }).click();
  await dialog.getByLabel('Code', { exact: true }).fill(code);
  await dialog.getByLabel('Nom', { exact: true }).fill('Mode de bruit');
  await dialog.getByLabel('Nom en anglais', { exact: true }).fill('Noise mode');
  await dialog.getByRole('button', { name: 'Ajouter un paramètre' }).click();
  const parameter = dialog.getByRole('group', { name: 'Paramètre 1' });
  await parameter.getByLabel('Code', { exact: true }).fill('mode');
  await parameter.getByLabel('Nom', { exact: true }).fill('Mode');
  await parameter.getByLabel('Sorte').selectOption({ label: 'Choix dans une liste' });
  await parameter.getByLabel('Code du choix 1').fill('calme');
  await parameter.getByLabel('Nom du choix 1', { exact: true }).fill('Calme');
  await parameter.getByLabel('Nom du choix 1 en anglais').fill('Quiet');
  await dialog.getByRole('button', { name: 'Ajouter', exact: true }).click();
  await expect(dialog).toBeHidden();
  await page.getByLabel('Rechercher', { exact: true }).fill(code);
  await expect(page.getByRole('region', { name: 'Liste des ordres' }).getByRole('row', { name: new RegExp(code) })).toContainText('1 paramètre');
  await expect(page.getByRole('region', { name: 'Liste des ordres' }).getByRole('row', { name: new RegExp(code) })).toContainText('Noise mode');

  // L'ordre envoyé par Kiwibi lui-même ne se touche pas.
  await page.getByLabel('Rechercher', { exact: true }).fill('unlink');
  await expect(page.getByRole('region', { name: 'Liste des ordres' })).toContainText('Envoyé par Kiwibi lui-même');
});

test('une annonce publiée apparaît dans Kiwibi sans recharger, se masque et se termine', async ({ page, browser }, info) => {
  // Une seule annonce à la fois pour tous les clients : un seul passage, sur ordinateur.
  test.skip(info.project.name !== 'ordinateur', 'Une annonce vaut pour tous les clients');
  test.slow();
  const text = `Essai de bandeau ${Date.now().toString(36)}`;
  const client = await browser.newPage({ baseURL: kiwibiUrl });
  await signUp(client);   // la session est ouverte
  await client.goto('/dashboard');
  await expect(client.getByRole('heading', { name: 'Accueil', level: 1 })).toBeVisible();

  await enter(page, 'Alix Test');
  await goTo(page, 'Annonces');
  // Une annonce laissée par un passage interrompu gênerait : on la termine.
  const list = page.getByRole('region', { name: 'Liste des annonces' });
  await expect(list.getByText(/Aucune annonce|À venir|En cours|Terminée/).first()).toBeVisible();
  while (await list.getByRole('button', { name: 'Terminer' }).count()) {
    await list.getByRole('button', { name: 'Terminer' }).first().click();
    await page.getByRole('dialog').getByRole('button', { name: 'Terminer' }).click();
    await expect(page.getByRole('dialog')).toBeHidden();
  }

  await page.getByRole('button', { name: 'Nouvelle annonce' }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Texte').fill(text);
  await expect(dialog.getByRole('region', { name: "Annonce de l'équipe Kiwibi" })).toContainText(text);
  await dialog.getByRole('button', { name: 'Publier' }).click();
  await expect(dialog).toBeHidden();
  await expect(list.getByRole('row', { name: new RegExp(text) })).toContainText('En cours');

  // La page déjà ouverte la reçoit sans recharger ; la page de connexion la demande en s'ouvrant.
  const banner = client.getByRole('region', { name: "Annonce de l'équipe Kiwibi" });
  await expect(banner).toContainText(text);
  const visitor = await browser.newPage({ baseURL: kiwibiUrl });
  await visitor.goto('/login');
  const entry = visitor.getByRole('region', { name: "Annonce de l'équipe Kiwibi" });
  await expect(entry).toContainText(text);
  await entry.getByRole('button', { name: "Masquer l'annonce" }).click();
  await expect(entry).toBeHidden();
  await visitor.reload();
  await expect(visitor.getByLabel('Adresse e-mail')).toBeVisible();
  await expect(entry).toBeHidden();

  // Terminée : elle quitte la page ouverte sans recharger.
  await list.getByRole('row', { name: new RegExp(text) }).getByRole('button', { name: 'Terminer' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Terminer' }).click();
  await expect(list.getByRole('row', { name: new RegExp(text) })).toContainText('Terminée');
  await expect(banner).toBeHidden();
});

test('l’administration se lit en anglais et garde ce choix dans le compte du collaborateur', async ({ page }) => {
  await enter(page, 'Alix Test');
  await page.getByRole('button', { name: 'Langue' }).click();
  await page.getByRole('menuitemradio', { name: 'English' }).click();
  await expect(page.getByRole('heading', { name: 'Dashboard' })).toBeVisible();
  await expect(page.locator('html')).toHaveAttribute('lang', 'en');
  await page.goto('/catalog');
  await expect(page.getByRole('tab', { name: /^Readings/ })).toBeVisible();

  // Un autre navigateur, sans choix enregistré : la langue du compte s'impose à la connexion.
  await page.evaluate(() => localStorage.clear());
  await page.reload();
  await expect(page.getByRole('heading', { name: 'Catalog' })).toBeVisible();
  const saved = await page.evaluate(async () => (await (await fetch('/api/me')).json()).language);
  expect(saved).toBe('en');
});

test("une question que l'assistant ne sait pas traiter arrive dans l'administration, sans le client", async ({ page, browser }) => {
  const client = await browser.newPage({ baseURL: kiwibiUrl });
  await signUp(client);
  await addKey(client, 'sk-essai-valide-0123456789wxyz');
  const code = Math.random().toString(36).slice(2, 10);
  await client.goto('/dashboard');
  await client.getByRole('button', { name: 'Assistant', exact: true }).click();
  const panel = client.getByRole('region', { name: 'Assistant' });
  await panel.getByRole('button', { name: "J'ai compris" }).click();
  await panel.getByLabel('Votre question').fill(`Besoin inconnu ${code} ?`);
  await panel.getByLabel('Votre question').press('Enter');
  await expect(panel.getByText('Je ne sais pas encore répondre à cela.')).toBeVisible({ timeout: 15_000 });
  await client.close();

  await enter(page, 'Alix Test');
  await goTo(page, 'Questions sans réponse');
  const row = page.getByRole('row', { name: new RegExp(`besoin inconnu ${code}`) });
  await expect(row).toBeVisible();
  // Le filtre par thème : un autre thème la cache, le sien la montre, sans erreur.
  await page.getByLabel('Thème').selectOption('photos');
  await expect(row).toBeHidden();
  await page.getByLabel('Thème').selectOption('other');
  await expect(row).toBeVisible();
  await expect(page.getByText('Une erreur est survenue', { exact: false })).toHaveCount(0);
  await page.getByLabel('Thème').selectOption('');
  await row.getByRole('button', { name: 'Marquer traité' }).click();
  await expect(row).toBeHidden();
  await page.getByText('Traitées', { exact: true }).click();
  await expect(page.getByRole('row', { name: new RegExp(`besoin inconnu ${code}`) })).toBeVisible();
  await page.goto('/journal');
  await expect(page.getByRole('row', { name: /Question marquée traitée/ }).first()).toBeVisible();
});


test("un super administrateur confie une clé d'IA à l'administration et règle son plafond", async ({ page }, info) => {
  const email = await enter(page, 'Camille Test');
  // Un administrateur ne voit pas l'entrée du menu, et l'adresse le renvoie à l'accueil.
  await expect(page.getByRole('link', { name: 'Paramètres' })).toHaveCount(0);
  await page.goto('/settings');
  await expect(page).not.toHaveURL(/\/settings/);
  promote(email);
  await page.reload();
  // Sur téléphone, le menu n'est dessiné qu'une fois ouvert.
  if (info.project.name !== 'mobile') await expect(page.getByRole('link', { name: 'Paramètres' })).toHaveAttribute('href', '/settings');
  await page.goto('/settings');
  const card = page.getByRole('region', { name: 'Intelligence artificielle' });
  // Les clés de l'administration sont communes à tous ses collaborateurs : un autre parcours a pu en poser une.
  const claude = card.locator('.kb-ai-key').first();
  await claude.locator('#ai-key-anthropic').fill(`sk-ant-e2e-admin-${Date.now()}-abcd`);
  await claude.getByRole('button').first().click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Votre mot de passe').fill(password);
  await dialog.getByRole('button', { name: 'Enregistrer' }).click();
  await expect(dialog).toBeHidden();
  // Le parcours de l'autre appareil a pu la remplacer aussitôt : seule la nôtre ou la sienne est montrée.
  await expect(claude.locator('#ai-key-anthropic')).toHaveValue('');
  await expect(claude.getByText('Clé enregistrée')).toBeVisible();
  // Le bouton de l'assistant vient avec la clé, sans recharger la page.
  await expect(page.getByRole('button', { name: 'Assistant', exact: true })).toBeVisible();

  const limit = card.getByLabel('Appels par mois, pour tous les collaborateurs');
  await expect(limit).not.toHaveValue('');
  // Un plafond qu'aucun autre parcours n'a laissé : sinon rien ne change, et rien n'est noté.
  const calls = String(500 + Math.floor(Math.random() * 9000));
  await limit.fill(calls);
  await card.getByRole('button', { name: 'Enregistrer' }).last().click();
  await dialog.getByLabel('Votre mot de passe').fill(password);
  await dialog.getByRole('button', { name: 'Enregistrer' }).click();
  await expect(dialog).toBeHidden();
  await expect(page.getByText('Plafond enregistré.')).toBeVisible();

  // Le journal est commun à tous les parcours, qui y écrivent en même temps : nos lignes peuvent avoir quitté la
  // première page. On les cherche donc par notre adresse, sur les premières pages.
  const ours: { kind: string; detail: string | null }[] = [];
  for (let number = 1; number <= 10 && ours.length < 2; number++) {
    const found = await (await page.request.get(`/api/journal?page=${number}`)).json();
    ours.push(...found.items.filter((a: { operator: string; kind: string }) => a.operator === email && a.kind.startsWith('ai-')));
  }
  expect(ours.map((a) => a.kind).sort()).toEqual(['ai-key-set', 'ai-limit-changed']);
  expect(ours.find((a) => a.kind === 'ai-limit-changed')?.detail).toContain(`→ ${calls}`);
  // La page les nomme : la plus récente des deux est encore en haut, sauf série très chargée.
  await goTo(page, 'Journal');
  await expect(page.getByRole('heading', { name: 'Actions des collaborateurs' })).toBeVisible();
});

test("un collaborateur pose une question à l'assistant de l'administration et retrouve sa conversation", async ({ page }) => {
  const email = await enter(page, 'Sacha Test');
  promote(email);
  // Une clé pour l'administration : le faux service d'IA accepte toute clé.
  const saved = await page.request.put('/api/ai/keys/anthropic', { data: { key: `sk-ant-e2e-admin-${Date.now()}-abcd`, password } });
  expect(saved.status()).toBe(204);
  await page.goto('/dashboard');
  await page.getByRole('button', { name: 'Assistant', exact: true }).click();
  const panel = page.getByRole('region', { name: 'Assistant' });
  await expect(panel.getByText(/Elle n'envoie jamais/)).toBeVisible();
  await panel.getByRole('button', { name: "J'ai compris" }).click();
  await expect(panel.getByLabel('Votre question')).toHaveAccessibleDescription(/Ne tapez pas de nom ni d'adresse/);
  await panel.getByLabel('Votre question').fill('Qui es-tu ?');
  await panel.getByRole('button', { name: 'Envoyer' }).click();
  await expect(panel.getByText("Je suis Kiwa, l'assistant de l'équipe.")).toBeVisible();

  await panel.getByRole('button', { name: 'Vos conversations' }).click();
  await expect(page.getByRole('region', { name: 'Conversations' }).getByText('Qui es-tu ?')).toBeVisible();

  // Sur téléphone, le volet couvre le menu.
  await page.locator('kiwibi-assistant-panel').getByRole('button', { name: 'Fermer' }).click();
  await goTo(page, 'Journal');
  await expect(page.getByText("Question à l'assistant").first()).toBeVisible();
});

test("un collaborateur entre dans Kiwibi avec l'accès que le client lui ouvre, et en sort quand il le ferme", async ({ page, browser }) => {
  const client = await browser.newPage({ baseURL: kiwibiUrl });
  const account = await signUp(client);
  await account.addPlace('Garage', null);
  await client.goto('/account?tab=assistance');
  await client.getByLabel("L'équipe peut aussi modifier le compte").check();
  await client.getByRole('button', { name: 'Ouvrir un accès' }).click();
  await client.getByLabel('Votre mot de passe Kiwibi').fill(password);
  await client.getByRole('button', { name: 'Ouvrir', exact: true }).click();
  await expect(client.getByRole('dialog')).toBeHidden();
  await expect(client.getByText('Ouvert', { exact: true })).toBeVisible();

  await enter(page, 'Camille Test');
  await goTo(page, 'Comptes clients');
  await openAccount(page, account.email);
  await openTab(page, 'Assistance');
  const card = page.getByRole('region', { name: 'Assistance' });
  await expect(card.getByText('Modifications permises')).toBeVisible();
  const opening = page.waitForEvent('popup');
  await card.getByRole('button', { name: 'Ouvrir Kiwibi pour ce compte' }).click();
  const helper = await opening;

  // Dans Kiwibi, avec les droits permis : les lieux, oui ; les utilisateurs et « Mon compte », non.
  await expect(helper.getByRole('status').filter({ hasText: 'Assistance Kiwibi' })).toContainText('Modifications permises');
  await expect(helper).not.toHaveURL(/#/);
  await helper.goto(`${kiwibiUrl}/places`);
  await expect(helper.getByText('Garage')).toBeVisible();
  await expect(helper.getByRole('link', { name: 'Utilisateurs' })).toHaveCount(0);
  await helper.goto(`${kiwibiUrl}/account`);
  await expect(helper).toHaveURL(/dashboard/);

  // Le client voit l'entrée, avec le prénom seul.
  await client.reload();
  await expect(client.getByText('Entrée dans le compte')).toBeVisible();
  await expect(client.locator('li', { hasText: 'Entrée dans le compte' })).toContainText('Camille');

  // Fermé : la session du collaborateur ne sert plus.
  await client.getByRole('button', { name: "Fermer l'accès" }).click();
  await client.getByRole('dialog').getByRole('button', { name: "Fermer l'accès" }).click();
  await expect(client.getByText('Fermé', { exact: true })).toBeVisible();
  await helper.reload();
  await expect(helper.getByRole('heading', { name: 'Connexion' })).toBeVisible();
  await expect(card.getByText('Fermé', { exact: true })).toBeVisible({ timeout: 15_000 });
});

test("l'état du parc se lit par version, et un super administrateur règle ses seuils dans « Paramètres »", async ({ page }, info) => {
  const email = await enter(page, 'Camille Parc');
  await page.goto('/fleet');
  await expect(page.getByRole('heading', { name: 'Par modèle et version' })).toBeVisible();
  await expect(page.getByRole('region', { name: 'Seuils vus par les clients' })).toHaveCount(0);

  promote(email);
  await page.goto('/settings');
  const limits = page.getByRole('region', { name: 'Seuils vus par les clients' });
  const field = limits.getByLabel('Coupures en 24 heures');
  await expect(field).toBeEnabled();
  // Les mêmes valeurs : les parcours de Kiwibi qui tournent en même temps lisent ces seuils.
  await expect(field).toHaveValue('5');
  await limits.getByRole('button', { name: 'Enregistrer' }).click();
  await expect(page.getByText('Seuils enregistrés. Les clients les voient tout de suite.')).toBeVisible();
  if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/admin-parc-${info.project.name}.png`, fullPage: true });
});

test("un super administrateur règle le délai de l'accueil des nouveaux comptes dans « Paramètres »", async ({ page }, info) => {
  const email = await enter(page, 'Camille Accueil');
  promote(email);
  await page.goto('/settings');
  const welcome = page.getByRole('region', { name: 'Accueil des nouveaux comptes' });
  const field = welcome.getByLabel("Délai avant l'e-mail d'aide (jours)");
  // La même valeur : les essais du serveur qui tournent en même temps lisent ce délai.
  await expect(field).toHaveValue('3');
  await welcome.getByRole('button', { name: 'Enregistrer' }).click();
  await expect(page.getByText('Délai enregistré.')).toBeVisible();

  // Les limites du bac à sable, enregistrées telles quelles pour la même raison.
  const sandbox = page.getByRole('region', { name: 'Bac à sable' });
  await expect(sandbox.getByLabel('Espaces ouverts en même temps')).toHaveValue('10');
  await expect(sandbox.getByLabel('Questions à Kiwa par espace')).toHaveValue('20');
  await sandbox.getByRole('button', { name: 'Enregistrer' }).click();
  await expect(page.getByText('Limites enregistrées.')).toBeVisible();
  if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/admin-parametres-${info.project.name}.png`, fullPage: true });
});

test("le pavé « À accompagner » ouvre la liste des comptes sans carte, avec leur premier branchement", async ({ page }) => {
  await enter(page, 'Camille Accompagne');
  await page.goto('/dashboard');
  await page.locator('.kb-stats').getByRole('link', { name: /À accompagner/ }).click();
  await expect(page).toHaveURL(/order=welcome/);
  await expect(page.getByLabel('Trier par')).toHaveValue('welcome');
  // La base des parcours peut n'avoir aucun compte à accompagner : la colonne se vérifie sur la liste complète.
  await page.getByLabel('Trier par').selectOption('recent');
  await expect(page.getByRole('heading', { name: 'Liste des comptes' })).toBeVisible();
  const table = page.locator('.kb-table');
  if (await table.count()) await expect(table).toContainText(/Fait le|Pas de lieu|Pas d'appareil|Appareil jamais connecté/);
});

test("un collaborateur répond à la demande d'aide d'un client, qui la voit arriver sans recharger", async ({ page, browser }) => {
  const client = await browser.newPage({ baseURL: kiwibiUrl });
  const account = await signUp(client);
  await client.goto('/support');
  await client.getByRole('button', { name: 'Écrire au support' }).click();
  await client.getByRole('dialog').getByLabel('Sujet').selectOption({ label: 'Une alerte ou un e-mail' });
  const text = `Je ne reçois pas les alertes de la cave (${Date.now()}).`;
  await client.getByRole('dialog').getByLabel('Votre message').fill(text);
  await client.getByRole('dialog').getByRole('button', { name: 'Envoyer' }).click();
  await expect(client.getByText('En attente de réponse')).toBeVisible();

  await enter(page, 'Camille Test');
  // Le menu compte les demandes en attente ; celle-ci se retrouve aussi dans la fiche du compte.
  await expect(page.locator('.kb-menu a[href="/help"]')).toContainText(/\d/);
  // La liste se filtre par sujet sans erreur (le sujet part en minuscules).
  await page.goto('/help');
  const filtered = page.waitForResponse((r) => r.url().includes('/api/help?') && r.url().includes('subject=alerts'));
  await page.getByLabel('Sujet').selectOption('alerts');
  expect((await filtered).status()).toBe(200);
  await expect(page.getByText('Une erreur est survenue', { exact: false })).toHaveCount(0);
  await goTo(page, 'Comptes clients');
  await openAccount(page, account.email);
  await openTab(page, 'Demandes');
  await page.getByRole('row', { name: new RegExp(text.replace(/[().]/g, '\\$&')) }).getByRole('link', { name: 'Une alerte ou un e-mail' }).click();
  await expect(page.getByRole('region', { name: 'Contexte' })).toContainText('/support');
  await page.getByLabel('Votre réponse').fill('Vérifiez « E-mails et notifications » dans « Mon compte ».');
  await page.getByRole('button', { name: 'Répondre' }).click();
  await expect(page.getByText("Camille, de l'équipe Kiwibi")).toBeVisible({ timeout: 15_000 });
  await expect(page.getByRole('button', { name: 'Laisser' })).toBeVisible();

  // Chez le client : la réponse et le nouvel état, sans recharger.
  await expect(client.getByText('Vérifiez « E-mails et notifications » dans « Mon compte ».')).toBeVisible({ timeout: 15_000 });
  await expect(client.getByText('Répondu', { exact: true })).toBeVisible();
  await expect(client.getByText("Camille, de l'équipe Kiwibi")).toBeVisible();
});

test("un collaborateur note un appel sur un compte, l'épingle et retrouve son rappel sur le tableau de bord", async ({ page, browser }) => {
  const client = await browser.newPage({ baseURL: kiwibiUrl });
  const account = await signUp(client);
  await client.close();

  await enter(page, 'Camille Notes');
  await goTo(page, 'Comptes clients');
  await openAccount(page, account.email);
  await openTab(page, 'Notes');
  await page.getByRole('button', { name: 'Écrire une note' }).click();
  let dialog = page.getByRole('dialog');
  await expect(dialog.getByText('Écrivez des faits, pas de jugement')).toBeVisible();
  await dialog.getByLabel('Sorte').selectOption({ label: 'Appel' });
  await dialog.getByLabel('Note', { exact: true }).fill('Appelé : la box a été changée.');
  await dialog.getByLabel('Épingler en tête de la fiche').check();
  await dialog.getByRole('button', { name: 'Ajouter la note' }).click();
  await expect(dialog).toBeHidden();
  await expect(page.getByRole('note', { name: 'Note épinglée' })).toContainText('Appelé : la box a été changée.');

  // Modifiée dans la même fenêtre ; supprimée, elle quitte aussi la tête de la fiche.
  const call = page.locator('.kb-note', { hasText: 'Appelé' });
  await call.getByRole('button', { name: 'Modifier' }).click();
  dialog = page.getByRole('dialog');
  await expect(dialog.getByLabel('Note', { exact: true })).toHaveValue('Appelé : la box a été changée.');
  await dialog.getByLabel('Note', { exact: true }).fill('Appelé : la box a été changée hier.');
  await dialog.getByRole('button', { name: 'Enregistrer' }).click();
  await expect(dialog).toBeHidden();
  await expect(page.getByRole('note', { name: 'Note épinglée' })).toContainText('changée hier');
  await page.locator('.kb-note', { hasText: 'Appelé' }).getByRole('button', { name: 'Supprimer' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Supprimer' }).click();
  await expect(page.getByRole('note', { name: 'Note épinglée' })).toHaveCount(0);

  // Un rappel pour aujourd'hui : il arrive sur le tableau de bord, puis disparaît une fois fait.
  await page.getByRole('button', { name: 'Écrire une note' }).click();
  dialog = page.getByRole('dialog');
  await dialog.getByLabel('Sorte').selectOption({ label: 'À faire' });
  await dialog.getByLabel('Note', { exact: true }).fill('Rappeler le client pour la sonde.');
  const today = new Date().toLocaleDateString('fr-FR', { timeZone: 'Europe/Paris' });
  await dialog.getByLabel('Rappel le (facultatif)').fill(today);
  await dialog.getByLabel('Rappel le (facultatif)').press('Enter');
  await dialog.getByRole('button', { name: 'Ajouter la note' }).click();
  await expect(dialog).toBeHidden();
  await expect(page.locator('.kb-note', { hasText: 'Rappeler le client' })).toContainText('Rappel le');

  await page.goto('/dashboard');
  const reminders = page.getByRole('region', { name: 'Mes rappels' });
  await expect(reminders).toContainText('Rappeler le client pour la sonde.');
  await reminders.getByRole('link').first().click();
  await expect(page).toHaveURL(/tab=notes/);
  await page.locator('.kb-note', { hasText: 'Rappeler le client' }).getByRole('button', { name: 'Marquer comme fait' }).click();
  await expect(page.locator('.kb-note', { hasText: 'Rappeler le client' })).toContainText('Fait');
  await page.goto('/dashboard');
  await expect(page.getByRole('heading', { name: 'Dernières actions' })).toBeVisible();
  await expect(page.getByRole('region', { name: 'Mes rappels' })).toHaveCount(0);
});

test("la recherche globale de l'administration trouve ses pages", async ({ page }) => {
  await enter(page, 'Camille Cherche');
  await page.keyboard.press('Control+k');
  const field = page.getByRole('combobox', { name: 'Rechercher' });
  await field.fill('questions');
  await field.press('Enter');
  await expect(page).toHaveURL(/\/questions$/);
  await page.getByRole('button', { name: 'Rechercher (Ctrl+K)' }).click();
  await expect(page.getByRole('group', { name: 'Récemment ouverts' })).toContainText('Questions sans réponse');
});

test("la recherche globale de l'administration trouve un appareil par son identifiant et ouvre l'onglet filtré", async ({ page, browser }) => {
  const client = await browser.newPage({ baseURL: kiwibiUrl });
  const account = await signUp(client);
  const place = await account.addPlace('Grange');
  const { deviceId } = await account.addDevice('Sonde', place.id);
  await client.close();

  await enter(page, 'Camille Trouve');
  await page.getByRole('button', { name: 'Rechercher (Ctrl+K)' }).click();
  await page.getByRole('combobox', { name: 'Rechercher' }).fill(deviceId.slice(0, 8));
  await page.getByRole('group', { name: 'Appareils' }).getByRole('option', { name: new RegExp(deviceId) }).click();
  await expect(page).toHaveURL(/tab=devices/);
  await expect(page.getByLabel('Rechercher', { exact: true })).toHaveValue(deviceId);
  await expect(page.getByRole('row')).toHaveCount(2);

  // L'adresse cherchée ouvre l'onglet « Utilisateurs » ; l'ouverture est notée au journal.
  await page.getByRole('button', { name: 'Rechercher (Ctrl+K)' }).click();
  await page.getByRole('combobox', { name: 'Rechercher' }).fill(account.email);
  await page.getByRole('group', { name: 'Utilisateurs' }).getByRole('option').first().click();
  await expect(page).toHaveURL(/tab=members/);
  await page.goto('/journal');
  await expect(page.getByText('Résultat de recherche ouvert').first()).toBeVisible();
});

test("un collaborateur invite un client, qui crée son compte avec le lien même si l'e-mail n'a pas pu partir d'ici", async ({ page, browser }) => {
  await enter(page, 'Camille Test');
  await goTo(page, 'Invitations');
  const guest = newEmail();
  await page.getByRole('button', { name: 'Inviter un client' }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Adresse e-mail').fill(guest);
  await dialog.getByLabel('Nom du compte proposé (facultatif)').fill('Famille Lemoine');
  await dialog.getByRole('button', { name: "Envoyer l'invitation" }).click();
  await expect(dialog).toBeHidden();

  // Kiwibi la prend aussitôt : ici, sans e-mails, il ne peut pas l'envoyer, et la liste le montre sans recharger.
  const row = page.getByRole('row').filter({ hasText: guest });
  await expect(row.getByText('Pas envoyée')).toBeVisible({ timeout: 15_000 });
  await expect(row.getByText("Cette installation de Kiwibi n'envoie pas d'e-mails.")).toBeVisible();

  // Le lien qu'un vrai e-mail aurait porté, posé comme Kiwibi le fait.
  const token = randomBytes(32).toString('base64url');
  const hash = createHash('sha256').update(token).digest('hex');
  execFileSync('docker', ['exec', 'kiwibi-postgres', 'psql', '-U', 'kiwibi', '-d', 'kiwibi_e2e', '-c',
    `UPDATE "SignUpInvitations" SET "TokenHash" = '${hash}', "SentAt" = now(), "ExpiresAt" = now() + interval '7 days', "Error" = NULL WHERE "Email" = '${guest}'`]);
  await page.reload();
  await expect(row.getByText('En attente')).toBeVisible();

  const client = await browser.newPage({ baseURL: kiwibiUrl });
  await client.goto(`/register#${token}`);
  await expect(client.getByText("Vous êtes invité par l'équipe Kiwibi.", { exact: false })).toBeVisible();
  await expect(client.getByLabel('Adresse e-mail')).toHaveValue(guest);
  await expect(client.getByLabel('Nom du compte')).toHaveValue('Famille Lemoine');
  await client.getByLabel('Votre nom').fill('Lou Lemoine');
  await client.getByLabel('Mot de passe').fill(password);
  await client.getByLabel('Confirmation').fill(password);
  await client.getByRole('button', { name: 'Créer le compte' }).click();
  await expect(client.getByRole('heading', { name: 'Accueil', level: 1 })).toBeVisible();

  // Le lien a servi ; l'administration le voit, et mène au compte créé.
  await client.context().clearCookies();
  await client.evaluate(() => localStorage.clear());
  await client.goto(`/register#${token}`);
  await expect(client.getByText('Ce lien d\'invitation a expiré, a déjà servi ou a été annulé.', { exact: false })).toBeVisible();
  await expect(row.getByRole('link', { name: 'Acceptée' })).toBeVisible({ timeout: 15_000 });
  await row.getByRole('link', { name: 'Acceptée' }).click();
  await expect(page).toHaveURL(/\/accounts\/[0-9a-f-]{36}/);
  await expect(page.getByRole('region', { name: 'Le compte' })).toBeVisible();
  await client.close();
});

test('une nouvelle liste d’appareils compatibles se relit, se met en service et se défait', async ({ page }, info) => {
  const shot = (name: string) => process.env['SHOTS'] ? page.screenshot({ path: `${process.env['SHOTS']}/${name}-${info.project.name}.png`, fullPage: true }) : null;
  const email = await enter(page, 'Camille Liste');
  await goTo(page, 'Catalogue');
  await expect(page.getByRole('tab', { name: /^Mesures/ })).toBeVisible();
  await expect(page.getByRole('tab', { name: 'Appareils compatibles' })).toHaveCount(0);
  promote(email);
  await page.reload();
  await page.getByRole('tab', { name: 'Appareils compatibles' }).click();
  // Le vrai serveur, sans source réglée : la liste livrée avec Kiwibi.
  await expect(page.getByRole('heading', { name: 'La liste est à jour' })).toBeVisible();
  const current = page.getByRole('region', { name: 'Liste en service' });
  await expect(current).toContainText('Livrée avec Kiwibi');
  await expect(current).toContainText("Aucune source n'est réglée sur ce serveur");

  // La suite, donnée par un faux serveur.
  const id = '01a2d6d8-0000-7000-8000-000000000001';
  const builtIn = { id: null, version: '26.149.0', count: 6069, servedAt: null, servedBy: null };
  const served = { id, version: '26.160.0', count: 6198, servedAt: '2027-01-02T10:00:00Z', servedBy: 'alex@example.com' };
  let lists: object = {
    inService: builtIn, machines: 1729, tried: 2, before: [], canCheck: true, busy: false, nextCheckAt: '2027-02-01T00:00:00+01:00',
    ready: { id, version: '26.160.0', foundAt: '2027-01-02T09:00:00Z', changes: { added: 131, more: 1, worse: 2, gone: 1 } },
    lastCheck: { at: '2027-01-02T09:00:00Z', outcome: 'fine', message: null },
  };
  const row = { kind: 'Capteur', about: 'Thermomètre', works: true, lost: [], gained: [] };
  const rows: Record<string, object[]> = {
    worse: [{ ...row, name: 'Exemple A-12', sort: 'worse', works: false, about: 'Demande un code que Kiwibi ne connaît pas' }, { ...row, name: 'Exemple T-4', sort: 'worse', lost: ['Humidité'] }],
    added: [{ ...row, name: 'Marque L-900', sort: 'added', gained: ['Allumer et éteindre', 'Luminosité'] }],
    gone: [{ ...row, name: 'Modèle 77-C', sort: 'gone' }], more: [{ ...row, name: 'Marque P-7', sort: 'more', gained: ['Puissance'] }],
  };
  const asked: unknown[] = [];
  await page.route('**/api/compatible', (route) => route.fulfill({ json: lists }));
  await page.route('**/api/compatible/changes?*', (route) => {
    const found = rows[new URL(route.request().url()).searchParams.get('sort')!];
    return route.fulfill({ json: { items: found, total: found.length, number: 1, size: 10 } });
  });
  await page.route('**/api/compatible/serve', (route) => {
    const chosen = (route.request().postDataJSON() as { id: string | null }).id;
    asked.push(chosen);
    lists = { ...lists, ready: null, inService: chosen ? served : builtIn, before: [chosen ? builtIn : served] };
    return route.fulfill({ status: 204 });
  });

  // Le tableau de bord le signale, et y mène.
  await page.goto('/dashboard');
  await page.getByRole('link', { name: 'Voir ce qui change' }).click();
  await expect(page.getByRole('heading', { name: 'Une nouvelle liste est prête' })).toBeVisible();
  const changes = page.getByRole('region', { name: 'Ce qui change' });
  await expect(changes.getByRole('button', { name: 'Réponse moins bonne (2)' })).toHaveAttribute('aria-pressed', 'true');
  await expect(changes.getByRole('listitem').filter({ hasText: 'Exemple A-12' })).toContainText('Ne marche plus');
  await expect(changes.getByRole('listitem').filter({ hasText: 'Exemple T-4' })).toContainText('Ne donne plus : humidité');
  // L'onglet ouvert se lit en entier, même sur téléphone.
  await expect(page.getByRole('tab', { name: 'Appareils compatibles' })).toBeInViewport({ ratio: 0.99 });
  await shot('compatible-prete');
  await changes.getByRole('button', { name: 'Nouveaux (131)' }).click();
  await expect(changes.getByRole('listitem').filter({ hasText: 'Marque L-900' })).toContainText('allumer et éteindre, luminosité');
  expect(await page.evaluate(() => document.documentElement.scrollWidth - innerWidth)).toBeLessThanOrEqual(0);

  await changes.getByRole('button', { name: 'Mettre en service' }).click();
  const dialog = page.getByRole('dialog');
  await expect(dialog).toContainText('2 appareils auront une réponse moins bonne.');
  await shot('compatible-demande');
  await dialog.getByRole('button', { name: 'Mettre en service' }).click();
  await expect(dialog).toBeHidden();
  await expect(page.getByRole('heading', { name: 'La liste est à jour' })).toBeVisible();
  await expect(current).toContainText('le 2 janvier 2027, par alex@example.com');
  await shot('compatible-apres');
  await page.getByRole('button', { name: 'Revenir à : Liste livrée avec Kiwibi' }).click();
  await dialog.getByRole('button', { name: 'Revenir à cette liste' }).click();
  await expect(dialog).toBeHidden();
  await expect(current).toContainText('Livrée avec Kiwibi');
  expect(asked).toEqual([id, null]);

  // Une liste douteuse est refusée, et la page le dit.
  lists = { ...lists, lastCheck: { at: '2027-01-02T09:00:00Z', outcome: 'shrunk', message: 'La nouvelle liste a perdu 4865 des 6069 appareils connus : elle a sans doute changé de forme.' } };
  await page.reload();
  await expect(page.getByRole('heading', { name: 'La nouvelle liste a été refusée' })).toBeVisible();
  await expect(page.getByText("Rien n'a changé pour les clients.")).toBeVisible();
});

test("« État du service » dit si le serveur va bien, et le menu ne le montre qu'aux super administrateurs", async ({ page }, info) => {
  const email = await enter(page, 'Dominique Service');
  await expect(page.getByRole('link', { name: 'État du service' })).toHaveCount(0);
  promote(email);
  await page.reload();
  await goTo(page, 'État du service');
  await expect(page.getByRole('heading', { name: 'État du service' })).toBeVisible();
  const services = page.getByRole('region', { name: 'Ce qui fait marcher Kiwibi' });
  // La première vérification attend les services qui n'existent pas ici.
  await expect(services.getByText('Base de données')).toBeVisible({ timeout: 15_000 });
  await expect(page.getByRole('region', { name: 'Disque' }).getByText(/% libres/)).toBeVisible();
  // Aucun serveur d'envoi pendant les parcours : la page le dit, sans proposer d'essai.
  await expect(page.getByRole('region', { name: 'E-mails' }).getByText('Pas réglés')).toBeVisible();
  await expect(page.getByRole('button', { name: "M'envoyer un e-mail d'essai" })).toBeHidden();
  if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/service-vrai-${info.project.name}.png`, fullPage: true });

  // Une panne, donnée par un faux serveur : la page dit quoi faire, et l'e-mail d'essai part.
  const day = (n: number) => new Date(Date.now() - n * 86_400_000).toISOString();
  await page.route('**/api/service', (route) => route.fulfill({ json: {
    at: new Date().toISOString(), level: 'problem',
    backups: { level: 'problem', doneAt: day(2), failedAt: day(0.6), bytes: 412e6, totalBytes: 6.1e9,
      days: Array.from({ length: 14 }, (_, i) => ({ day: day(13 - i).slice(0, 10), done: i < 12, failed: i === 12 })) },
    disk: { level: 'warning', free: 22e9, total: 240e9, fullInDays: 12, databaseBytes: 18e9, memoryUsed: 11e9, memoryTotal: 30e9, upSince: day(34) },
    mails: { level: 'good', connects: true, sentAt: day(0.02), failedAt: null, today: { sent: 38, refused: 0, failed: 0 }, week: { sent: 214, refused: 1, failed: 0 } },
    certificates: { level: 'good', items: [{ host: 'app.example.com', endsAt: day(-63.5) }, { host: 'cards', endsAt: day(-3300) }] },
    services: { level: 'warning', items: [{ name: 'database', answers: true, essential: true }, { name: 'mosquitto', answers: true, essential: true }, { name: 'video', answers: false, essential: false }] },
    incidents: [{ subject: 'backups', since: day(0.9), told: true, endedAt: null }, { subject: 'mails', since: day(6), told: true, endedAt: day(5.98) }],
  } }));
  await page.route('**/api/service/mail', (route) => route.fulfill({ status: 204 }));
  await page.reload();
  await expect(page.getByRole('heading', { name: 'Une action est nécessaire' })).toBeVisible();
  await expect(page.getByRole('region', { name: 'Sauvegardes' }).getByText('./backup.sh')).toBeVisible();
  // Rien ne déborde de sa carte.
  expect(await page.locator('.kb-service > .card').evaluateAll((cards) => cards.filter((c) => c.scrollWidth > c.clientWidth).length)).toBe(0);
  await expect(page.getByText(/plein dans 12\sjours environ/)).toBeVisible();
  if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/service-panne-${info.project.name}.png`, fullPage: true });
  await page.getByRole('button', { name: "M'envoyer un e-mail d'essai" }).click();
  await expect(page.getByText("E-mail d'essai envoyé : regardez votre boîte de réception.")).toBeVisible();
  await goTo(page, 'Tableau de bord');
  await expect(page.getByText('Le serveur de Kiwibi demande votre attention.')).toBeVisible();
});
