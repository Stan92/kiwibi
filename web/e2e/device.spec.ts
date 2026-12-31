import { expect, test } from '@playwright/test';
import { described, goTo, newEmail, openJournal, openOrders, openTab, password, plugIn, signUp } from './kiwibi';

test('créer son compte, un lieu, un appareil, et le voir arriver en direct', async ({ page }) => {
  await page.goto('/register');
  await page.getByLabel('Votre nom').fill('Camille Martin');
  await page.getByLabel('Nom du compte').fill('Famille Martin');
  await page.getByLabel('Adresse e-mail').fill(newEmail());
  await page.getByLabel('Mot de passe').fill(password);
  await page.getByLabel('Confirmation').fill(password);
  await page.getByRole('button', { name: 'Créer le compte' }).click();
  await expect(page).toHaveURL('/dashboard');

  const dialog = page.getByRole('dialog');
  await goTo(page, 'Lieux et carte');
  await page.getByRole('button', { name: 'Ajouter un lieu' }).click();
  await dialog.getByLabel('Nom').fill('Maison');
  await dialog.getByRole('button', { name: 'Ajouter' }).click();
  await expect(dialog).toBeHidden();
  await expect(page.getByRole('listitem').filter({ hasText: 'Maison' })).toContainText('Aucun appareil');

  await goTo(page, 'Appareils');
  await page.getByRole('button', { name: 'Ajouter', exact: true }).click();
  await dialog.getByLabel('Nom').fill('Salon');
  await dialog.getByLabel('Catégorie').selectOption({ label: 'Montre et horloge' });
  await dialog.getByRole('button', { name: 'Ajouter' }).click();
  await expect(dialog).toContainText('Il ne sera plus affiché');
  await expect(dialog.getByRole('img', { name: 'QR code à scanner' })).toBeVisible();
  const code = await dialog.getByLabel('Code de connexion').inputValue();
  await dialog.getByText("Saisir l'identifiant et la clé séparément").click();
  const access = {
    deviceId: await dialog.getByLabel('Identifiant').inputValue(),
    key: await dialog.getByLabel('Clé', { exact: true }).inputValue(),
  };
  // Selon les réglages du PC, le certificat du serveur suit, après « # ».
  expect(code).toContain(`mqtts://${access.deviceId}:${access.key}@cartes.example:8883/kiwibi-e2e`);
  await dialog.getByRole('button', { name: "J'ai copié le code" }).click();
  // La catégorie choisie donne la vignette, nommée au survol.
  await expect(page.getByRole('row').filter({ hasText: 'Salon' }).locator('.kb-kind')).toHaveAttribute('title', 'Montre et horloge');

  const row = page.getByRole('row').filter({ hasText: 'Salon' });
  await expect(row.getByText('Hors ligne').filter({ visible: true })).toBeVisible();
  const unplug = plugIn(access);
  try {
    // Sans recharger la page.
    await expect(row.getByText('En ligne').filter({ visible: true })).toBeVisible({ timeout: 15_000 });
    await expect(row.getByText('°C').filter({ visible: true })).toBeVisible();
  } finally {
    unplug();
  }
});

test('commander un appareil, puis le supprimer', async ({ page }) => {
  const account = await signUp(page);
  const access = await account.addDevice('Salon', (await account.addPlace('Maison')).id);
  const unplug = plugIn(access);
  try {
    await page.goto(`/devices/${access.deviceId}`);
    await openOrders(page);
    await page.getByRole('button', { name: 'Allumer' }).click();
    // Un message bref annonce la fin de la commande, et l'appareil annonce lui-même son nouvel état.
    await expect(page.getByRole('status').filter({ hasText: 'Marche ou arrêt : Allumer' })).toBeVisible({ timeout: 15_000 });
    await expect(page.getByRole('button', { name: 'Allumer' })).toHaveAttribute('aria-pressed', 'true');

    await page.getByLabel('Message à afficher').fill('Le colis est arrivé');
    await page.getByRole('button', { name: 'Envoyer' }).click();
    await openJournal(page, 'Commandes envoyées');
    await expect(page.getByRole('row').filter({ hasText: 'Le colis est arrivé' })).toContainText(/Dominique Durand.*Fait/, { timeout: 15_000 });

    await openOrders(page);
    await page.getByRole('tab', { name: 'Dessin' }).click();
    const form = page.locator('form').filter({ has: page.getByLabel('Zone de dessin') });
    await expect(form.getByRole('button', { name: 'Envoyer' })).toBeDisabled();
    await form.getByRole('button', { name: 'Rouge' }).click();
    const pad = form.getByLabel('Zone de dessin');
    await pad.scrollIntoViewIfNeeded();
    const box = (await pad.boundingBox())!;
    // Dans le bas de la feuille : sur téléphone, les messages brefs en couvrent le haut un instant.
    await page.mouse.move(box.x + 40, box.y + 160);
    await page.mouse.down();
    await page.mouse.move(box.x + 120, box.y + 270, { steps: 5 });
    await page.mouse.up();
    await form.getByLabel('Légende (facultatif)').fill('Une flèche');
    await form.getByRole('button', { name: 'Envoyer' }).click();
    await expect(pad.locator('polyline')).toHaveCount(0);
    await openJournal(page, 'Commandes envoyées');
    await expect(page.getByRole('row').filter({ hasText: '1 trait · Une flèche' })).toContainText('Fait', { timeout: 15_000 });

    // Les gestes rares sont dans le menu de l'en-tête.
    await page.getByRole('button', { name: 'Autres actions', exact: true }).click();
    await page.getByRole('button', { name: 'Mettre à la corbeille', exact: true }).click();
    await page.getByRole('dialog').getByRole('button', { name: 'Mettre à la corbeille' }).click();
    await expect(page).toHaveURL('/devices');
    await expect(page.getByText("Aucun appareil pour l'instant.")).toBeVisible();
  } finally {
    unplug();
  }
});

test("dire qu'il n'y a personne sur une photo", async ({ page }) => {
  const account = await signUp(page);
  const access = await account.addDevice('Entrée', (await account.addPlace('Maison')).id);
  const unplug = plugIn(access, undefined, true);
  try {
    await page.goto(`/devices/${access.deviceId}`);
    const photos = page.getByRole('region', { name: 'Photos' });
    await openOrders(page);
    await page.getByRole('button', { name: 'Prendre une photo', exact: true }).click();
    await openTab(page, 'Photos');
    const thumbnail = photos.getByRole('button', { name: /Personne détectée/ });
    await expect(thumbnail).toContainText('score 66');
    await thumbnail.click();
    const large = page.getByRole('dialog', { name: 'Personne détectée' });
    await large.getByRole('button', { name: "Ce n'est pas une personne" }).click();
    await expect(large).toBeHidden();
    await expect(thumbnail).toContainText('pas une personne');

    // On peut revenir sur cet avis.
    await thumbnail.click();
    await large.getByRole('button', { name: "C'est bien une personne" }).click();
    await expect(large).toBeHidden();
    await expect(thumbnail).not.toContainText('pas une personne');
  } finally {
    unplug();
  }
});

test('recevoir des photos, puis les effacer', async ({ page }) => {
  const account = await signUp(page);
  const access = await account.addDevice('Entrée', (await account.addPlace('Maison')).id);
  const unplug = plugIn(access);
  try {
    await page.goto(`/devices/${access.deviceId}`);
    // Une photo demandée arrive seule, s'ouvre en grand et s'efface.
    const photos = page.getByRole('region', { name: 'Photos' });
    await openOrders(page);
    await expect(page.getByRole('tab', { name: 'Photos' })).toBeHidden();   // pas de rubrique sans photo
    await page.getByRole('button', { name: 'Prendre une photo', exact: true }).click();
    await openTab(page, 'Photos');
    const picture = photos.getByRole('img', { name: 'Photo demandée' });
    await expect(picture).toBeVisible({ timeout: 15_000 });
    await expect.poll(() => picture.evaluate((image: HTMLImageElement) => image.naturalWidth)).toBe(160);
    await photos.getByRole('button', { name: /Photo demandée/ }).click();
    await page.getByRole('dialog').getByRole('button', { name: 'Supprimer' }).click();
    const sure = page.getByRole('dialog', { name: 'Supprimer une photo' });
    await sure.getByRole('button', { name: 'Supprimer' }).click();
    await expect(sure).toBeHidden();
    // Plus de photo : la rubrique disparaît, et la page revient aux commandes.
    await expect(page.getByRole('tab', { name: 'Photos' })).toBeHidden();

    // On en choisit une sur deux, puis on efface tout.
    const thumbnails = photos.getByRole('button', { name: /Photo demandée/ });
    await openOrders(page);
    for (let count = 1; count <= 2; count++) {
      await page.getByRole('button', { name: 'Prendre une photo', exact: true }).click();
      await expect(page.getByRole('tab', { name: `Photos ${count}` })).toBeVisible({ timeout: 15_000 });
    }
    await openTab(page, 'Photos');
    await expect(thumbnails).toHaveCount(2);
    await photos.getByRole('button', { name: 'Sélectionner' }).click();
    await expect(photos.getByRole('button', { name: 'Supprimer (0)' })).toBeDisabled();
    await thumbnails.first().click();
    await expect(thumbnails.first()).toHaveAttribute('aria-pressed', 'true');
    await photos.getByRole('button', { name: 'Supprimer (1)' }).click();
    await page.getByRole('dialog', { name: 'Supprimer la sélection' }).getByRole('button', { name: 'Supprimer' }).click();
    await expect(thumbnails).toHaveCount(1);
    await expect(page.getByRole('dialog')).toBeHidden();
    await photos.getByRole('button', { name: 'Tout supprimer' }).click();
    await page.getByRole('dialog', { name: 'Supprimer toutes les photos' }).getByRole('button', { name: 'Supprimer' }).click();
    await expect(page.getByRole('dialog')).toBeHidden();
    await expect(page.getByRole('tab', { name: 'Photos' })).toBeHidden();
  } finally {
    unplug();
  }
});

test('hors ligne, un appareil ne reçoit aucune commande', async ({ page }, info) => {
  const account = await signUp(page);
  const access = await account.addDevice('Salon', (await account.addPlace('Maison')).id);
  const unplug = plugIn(access);
  try {
    await page.goto(`/devices/${access.deviceId}`);
    await openOrders(page);
    await expect(page.getByRole('button', { name: 'Allumer' })).toBeEnabled();
    await page.getByLabel('Message à afficher').fill('Le colis est arrivé');
    await expect(page.getByRole('button', { name: 'Envoyer' })).toBeEnabled();
  } finally {
    unplug();
  }
  // Sans recharger la page : le serveur MQTT remarque la disparition de la carte en quelques dizaines de secondes.
  await expect(page.getByText('Cet appareil est hors ligne : il ne peut rien recevoir.')).toBeVisible({ timeout: 45_000 });
  await expect(page.getByRole('button', { name: 'Allumer' })).toBeDisabled();
  await expect(page.getByRole('button', { name: 'Envoyer' })).toBeDisabled();
  if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/hors-ligne-${info.project.name}.png`, fullPage: true });
});

test('le QR code d\'une nouvelle carte ouvre son code de connexion, sans le laisser dans l\'adresse', async ({ page }) => {
  const code = 'mqtts://d-abc:cle@cartes.example:8883/kiwibi-e2e#Q2VydGlmaWNhdA==';
  await page.goto(`/connect#${encodeURIComponent(code)}`);
  await expect(page.getByLabel('Code de connexion')).toHaveValue(code);
  expect(new URL(page.url()).hash).toBe('');

  // Une autre page entre les deux : changer seulement ce qui suit « # » ne recharge rien.
  await page.goto('about:blank');
  await page.goto('/connect#https%3A%2F%2Failleurs.example');
  await expect(page.getByText('Cette page s\'ouvre en scannant le QR code')).toBeVisible();
});

test('délier une carte demande le mot de passe, et une nouvelle clé la relie', async ({ page }) => {
  const account = await signUp(page);
  await account.addDevice('Salon', (await account.addPlace('Maison')).id);
  await page.goto('/devices');
  const dialog = page.getByRole('dialog');
  const row = page.getByRole('row').filter({ hasText: 'Salon' });

  const more = page.getByRole('button', { name: 'Autres actions pour Salon' });
  await more.click();
  await page.getByRole('button', { name: 'Délier la carte de Salon' }).click();
  await dialog.getByLabel('Votre mot de passe Kiwibi').fill('Autre-mot-de-passe-9');
  await dialog.getByRole('button', { name: 'Délier' }).click();
  await expect(dialog.getByRole('alert')).toContainText("n'est pas le bon");
  await dialog.getByLabel('Votre mot de passe Kiwibi').fill(password);
  await dialog.getByRole('button', { name: 'Délier' }).click();
  await expect(dialog).toBeHidden();
  await expect(row.getByText('Non reliée', { exact: true }).filter({ visible: true })).toBeVisible();
  await more.click();
  await expect(page.getByRole('button', { name: 'Délier la carte de Salon' })).toHaveCount(0);
  await page.getByRole('button', { name: 'Relier une carte à Salon' }).click();
  await dialog.getByRole('button', { name: 'Relier une carte' }).click();
  await expect(dialog.getByLabel('Code de connexion')).toHaveValue(/^mqtts:/);
  await dialog.getByRole('button', { name: "J'ai copié le code" }).click();
  await expect(dialog).toBeHidden();
  await expect(row.getByText('Hors ligne').filter({ visible: true })).toBeVisible();
});

test('commander une carte qui se décrit elle-même, sans rien au catalogue', async ({ page }) => {
  const account = await signUp(page);
  const access = await account.addDevice('Lampe', (await account.addPlace('Bureau')).id);
  const unplug = plugIn(access, '../tools/Kiwibi.Simulator/contrat-exemple.json');
  try {
    await page.goto(`/devices/${access.deviceId}`);
    // Son modèle, sa mesure et ses commandes viennent d'elle.
    const summary = page.getByRole('region', { name: 'Appareil' }).first();
    await described(page, 'Lampe de bureau', '(Atelier)');
    // Les versions de son programme et du SDK qu'il utilise.
    await described(page, '1.0.0', '0.10.0');
    await expect(page.getByText(/^\d+ lm$/)).toBeVisible({ timeout: 15_000 });
    const light = page.getByRole('region', { name: 'Lumière' });
    await openOrders(page);

    await light.getByLabel('Intensité (%)').fill('40');
    await light.getByRole('button', { name: 'Envoyer' }).click();
    await light.getByRole('button', { name: 'Chaude' }).click();
    await expect(light.getByRole('button', { name: 'Chaude' })).toHaveAttribute('aria-pressed', 'true', { timeout: 15_000 });
    await openJournal(page, 'Commandes envoyées');
    await expect(page.getByRole('row').filter({ hasText: 'Intensité' }).first()).toContainText(/40 %.*Fait/);

    // Ce qu'elle a décrit sert aussi aux règles d'alerte.
    await openTab(page, 'Alertes');
    await page.getByRole('button', { name: /Ajouter/ }).first().click();
    const dialog = page.getByRole('dialog');
    await dialog.getByRole('button', { name: 'Quelque chose arrive' }).click();
    await expect(dialog.getByLabel('Événement').locator('option', { hasText: 'Lampe renversée' })).toHaveCount(1);

    // Ses descriptions ne vont à l'assistant qu'une fois lues et acceptées ; ce qu'elle garde pour soi reste fermé.
    // Un administrateur peut aussi écrire les siennes, que Kiwibi montre à la place.
    await dialog.getByRole('button', { name: 'Annuler' }).click();
    await summary.getByRole('button', { name: 'descriptions à lire' }).click();
    const panel = page.getByRole('tabpanel');
    await expect(panel.getByText('Texte de la carte : « Trois éclats brefs, pour retrouver la lampe. »')).toBeVisible();
    await expect(panel.getByLabel('Garder « Lampe renversée » pour moi')).toBeChecked();
    if (process.env['SHOTS']) await page.waitForTimeout(500);
    if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/description-${test.info().project.name}.png`, fullPage: true });
    await panel.getByLabel('Éclat', { exact: true }).fill('Lumière de la lampe, en lumens.');
    await panel.getByLabel("Donner les textes de la carte à l'assistant").check();
    await panel.getByRole('button', { name: 'Enregistrer' }).click();
    await expect(page.getByText('Description enregistrée.')).toBeVisible();
    // L'appareil est relu après l'enregistrement : sur une machine chargée, cela prend quelques secondes.
    await expect(summary.getByRole('button', { name: 'descriptions à lire' })).toBeHidden({ timeout: 15_000 });
    await expect(panel.getByRole('button', { name: 'Reprendre le texte de la carte' })).toBeVisible({ timeout: 15_000 });
    await openTab(page, 'Mesures');
    await page.getByRole('tabpanel').getByRole('button', { name: /^Éclat/ }).click();
    await expect(page.getByText('Lumière de la lampe, en lumens.')).toBeVisible();

    // Dans la liste des appareils aussi.
    await page.goto('/devices');
    await expect(page.getByText('Lampe de bureau').first()).toBeVisible();
  } finally {
    unplug();
  }
});

test('une carte qui traduit ses textes se lit dans la langue de la personne', async ({ page }) => {
  const account = await signUp(page);
  const access = await account.addDevice('Lampe', (await account.addPlace('Bureau')).id);
  const unplug = plugIn(access, '../tools/Kiwibi.Simulator/contrat-exemple.json');
  try {
    await page.goto(`/devices/${access.deviceId}`);
    await described(page, 'Lampe de bureau', '(Atelier)');
    await openOrders(page);
    await page.getByRole('button', { name: 'Langue' }).click();
    await page.getByRole('menuitemradio', { name: 'English' }).click();

    // Ses textes anglais, sans recharger la page.
    await expect(page.locator('.kb-tech')).toContainText('Desk lamp', { timeout: 15_000 });
    const light = page.getByRole('region', { name: 'Light' });
    await expect(light.getByLabel('Brightness (%)')).toBeVisible();
    await expect(light.getByRole('button', { name: 'Warm' })).toBeVisible();
    await expect(light.getByText('Three short flashes, to find the lamp.')).toBeVisible();

    // De retour en français, ceux de la carte.
    await page.getByRole('button', { name: 'Language' }).click();
    await page.getByRole('menuitemradio', { name: 'Français' }).click();
    await expect(page.getByRole('region', { name: 'Lumière' }).getByRole('button', { name: 'Chaude' })).toBeVisible({ timeout: 15_000 });
  } finally {
    unplug();
  }
});

test('la cloche compte les événements arrivés depuis la dernière ouverture du volet', async ({ page }) => {
  const account = await signUp(page);
  const access = await account.addDevice('Salon', (await account.addPlace('Maison')).id);
  await page.goto('/dashboard');
  const bell = page.getByRole('button', { name: /^Derniers événements/ });
  await expect(bell).toHaveAccessibleName('Derniers événements');

  const unplug = plugIn(access);
  try {
    // Son passage en ligne est un événement nouveau, compté sans recharger la page.
    await expect(bell).toHaveAccessibleName(/^Derniers événements, \d+ nouveaux?$/, { timeout: 20_000 });
    await bell.click();
    await expect(page.getByRole('region', { name: 'Événements', exact: true })).toContainText('Salon');
    await page.getByRole('button', { name: 'Fermer' }).click();
    await expect(bell).toHaveAccessibleName('Derniers événements');
  } finally {
    unplug();
  }
});
