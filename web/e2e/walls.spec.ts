import { expect, test } from '@playwright/test';
import { choose, described, goTo, plugIn, signUp } from './kiwibi';

test('un écran mural se compose sur sa page, se relie par un code et se délie', async ({ page, request }, info) => {
  test.slow();
  const user = await signUp(page);
  await user.addPlace('Entrée');
  await user.addPlace('Garage');
  await page.goto('/');
  await goTo(page, 'Écrans muraux');
  await expect(page.getByText('Aucun écran mural pour le moment.')).toBeVisible();

  await page.getByRole('link', { name: 'Ajouter un écran mural' }).click();
  await expect(page).toHaveURL(/\/walls\/new$/);
  const preview = page.getByRole('region', { name: 'Composition' });
  // Un écran neuf commence par l'heure et « À voir ».
  await expect(preview.getByRole('listitem', { name: 'Heure' })).toBeVisible();
  await expect(preview.getByRole('listitem', { name: 'À voir' })).toBeVisible();
  await page.getByLabel('Nom').fill("Tablette de l'entrée");

  // Un lieu, puis la météo.
  await preview.getByRole('button', { name: 'Ajouter un widget' }).click();
  let dialog = page.getByRole('dialog', { name: 'Ajouter un widget' });
  // L'heure est déjà là, et les boutons ne sont pas permis.
  await expect(dialog.getByRole('radio', { name: /Heure/ })).toBeDisabled();
  await expect(dialog.getByRole('radio', { name: /Bouton/ })).toBeDisabled();
  await dialog.getByText('Lieu', { exact: true }).click();
  await dialog.getByRole('combobox', { name: 'Lieu' }).selectOption({ label: 'Entrée' });
  await expect(dialog.getByRole('radio', { name: 'Toute la largeur' })).toBeChecked();
  await dialog.getByRole('button', { name: 'Ajouter' }).click();
  await expect(dialog).toBeHidden();
  await preview.getByRole('button', { name: 'Ajouter un widget' }).click();
  dialog = page.getByRole('dialog', { name: 'Ajouter un widget' });
  await dialog.getByText('Météo', { exact: true }).click();
  await dialog.getByRole('button', { name: 'Ajouter' }).click();
  await expect(dialog).toBeHidden();

  // La météo passe en tête, au clavier, puis devient large.
  const weather = preview.getByRole('listitem', { name: 'Météo' });
  const grip = weather.getByRole('button', { name: /^Déplacer Météo/ });
  for (let i = 0; i < 3; i++) await grip.press('ArrowLeft');
  await expect(preview.getByRole('listitem').first()).toHaveAccessibleName('Météo');
  await weather.getByRole('button', { name: 'Actions de Météo' }).click();
  await page.getByRole('menu').getByRole('button', { name: 'Large', exact: true }).click();
  await expect(weather).toHaveClass(/kb-size-2/);
  if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/wall-editor-${info.project.name}.png`, fullPage: true });
  await page.getByRole('button', { name: "Créer l'écran" }).click();

  // Créé, il propose aussitôt son code.
  const link = page.getByRole('dialog', { name: "Relier « Tablette de l'entrée »" });
  await expect(link.getByLabel('Lien à ouvrir sur la tablette')).toHaveValue(/\/wall#[A-Z2-9]{4}-[A-Z2-9]{4}$/);
  await expect(link.getByText(/^[A-Z2-9]{4}-[A-Z2-9]{4}$/)).toBeVisible();
  await expect(link.getByRole('heading', { name: 'iPad ou iPhone (Safari)' })).toBeVisible();
  if (process.env['SHOTS']) { await page.waitForTimeout(500); await page.screenshot({ path: `${process.env['SHOTS']}/wall-link-${info.project.name}.png` }); }
  await expect(link.getByRole('img', { name: 'QR code à scanner' })).toBeVisible();
  const address = await link.getByLabel('Lien à ouvrir sur la tablette').inputValue();
  await link.getByRole('button', { name: 'Terminé' }).click();
  await expect(link).toBeHidden();

  const card = page.getByRole('listitem', { name: "Tablette de l'entrée" });
  await expect(card).toContainText('Aucune tablette');
  await expect(card).toContainText('Entrée · 4 widgets');
  await expect(card).toContainText('Lecture seule');
  await expect(card).toContainText('Nuit de 22:00 à 07:00');

  // Rouvert, il garde l'ordre ; quitter sans enregistrer demande une confirmation.
  await choose(card, "Modifier Tablette de l'entrée");
  await expect(page.getByRole('region', { name: 'Composition' }).getByRole('listitem').first()).toHaveAccessibleName('Météo');
  await page.getByLabel('Mode nuit').uncheck();
  await page.getByRole('link', { name: 'Annuler' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Quitter' }).click();
  await expect(page).toHaveURL(/\/walls$/);

  // La tablette arrive avec le code, dans un navigateur à part.
  const entered = await request.post('/api/auth/wall', { data: { code: address.split('#')[1] } });
  expect(entered.ok()).toBeTruthy();
  await page.reload();
  await expect(card).toContainText('Reliée');
  if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/walls-${info.project.name}.png`, fullPage: true });

  await choose(card, "Délier la tablette de Tablette de l'entrée");
  await page.getByRole('dialog').getByRole('button', { name: 'Délier' }).click();
  await expect(card).toContainText('Aucune tablette');

  await choose(card, "Supprimer Tablette de l'entrée");
  await page.getByRole('dialog').getByRole('button', { name: 'Supprimer' }).click();
  await expect(page.getByText('Aucun écran mural pour le moment.')).toBeVisible();
});

test("la tablette montre les mesures de ses lieux, en direct, et dit quand elle n'est plus reliée", async ({ page, browser }, info) => {
  test.slow();
  const user = await signUp(page);
  const hall = await user.addPlace('Entrée');
  const attic = await user.addPlace('Grenier');
  const sensor = await user.addDevice('Capteur du couloir', hall.id);
  await user.addDevice('Coffre du grenier', attic.id);
  const wall = await user.addWall("Tablette de l'entrée", [hall.id]);

  const mobile = info.project.name === 'mobile';
  const tablet = await browser.newContext(mobile ? { viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true } : { viewport: { width: 1280, height: 800 } });
  const screen = await tablet.newPage();
  await screen.goto(wall.address);
  // Le code ne reste pas dans l'adresse.
  await expect(screen).toHaveURL(/\/wall$/);
  await expect(screen.getByRole('heading', { level: 1 })).toHaveText('Entrée');
  await expect(screen.getByText('Capteur du couloir est hors ligne')).toBeVisible();
  // Le grenier n'est pas montré.
  await expect(screen.getByText('Coffre du grenier')).toHaveCount(0);

  // La carte s'allume : ses mesures arrivent sans recharger.
  const unplug = plugIn(sensor);
  try {
    await expect(screen.getByText('Tout va bien')).toBeVisible({ timeout: 30_000 });
    await expect(screen.getByRole('article').filter({ hasText: 'Capteur du couloir' }).getByText('°C')).toBeVisible({ timeout: 30_000 });
    if (process.env['SHOTS']) {
      await screen.screenshot({ path: `${process.env['SHOTS']}/wall-screen-${info.project.name}.png` });
      if (!mobile) {
        await screen.setViewportSize({ width: 800, height: 1280 });
        await screen.screenshot({ path: `${process.env['SHOTS']}/wall-screen-portrait.png` });
      }
    }
  } finally {
    unplug();
  }

  // Rouverte depuis l'écran d'accueil (« / »), la tablette revient sur son écran.
  await screen.goto('/');
  await expect(screen).toHaveURL(/\/wall$/);
  await expect(screen.getByRole('heading', { level: 1 })).toHaveText('Entrée');

  // Délié : au prochain affichage, la tablette le dit, et la page de connexion lui redevient ouverte.
  await user.unlinkWall(wall.id);
  await screen.reload();
  await expect(screen.getByRole('heading', { name: "Cet écran n'est pas relié" })).toBeVisible();
  await screen.goto('/');
  await expect(screen).toHaveURL(/\/login/);
  await tablet.close();
});

test('la nuit, la tablette passe en sombre et baisse la lumière', async ({ page, browser }, info) => {
  const user = await signUp(page);
  const hall = await user.addPlace('Entrée');
  await user.addDevice('Capteur du couloir', hall.id);
  // Une nuit qui couvre presque toute la journée : l'essai tombe dedans quelle que soit l'heure.
  const wall = await user.addWall('Tablette de nuit', [hall.id], { nightFrom: '00:00', nightTo: '23:59' });
  const tablet = await browser.newContext({ viewport: { width: 1280, height: 800 } });
  const screen = await tablet.newPage();
  await screen.goto(wall.address);
  await expect(screen.locator('kiwibi-wall, .kb-wall').first()).toHaveClass(/kb-wall-night/);
  await expect(screen.locator('html')).toHaveAttribute('data-bs-theme', 'dark');
  if (process.env['SHOTS']) await screen.screenshot({ path: `${process.env['SHOTS']}/wall-night-${info.project.name}.png` });
  await tablet.close();
});

test("un bouton choisi pour l'écran allume une ampoule depuis la tablette", async ({ page, browser }, info) => {
  test.slow();   // l'ampoule simulée répond après une seconde au moins
  const user = await signUp(page);
  const home = await user.addPlace('Maison');
  const gateway = await user.addDevice('Home', home.id);
  const unplug = plugIn(gateway, '../tools/Kiwibi.Simulator/contrat-ampoules.json');
  try {
    await page.goto(`/devices/${gateway.deviceId}`);
    await described(page);

    // Sur la page de l'écran : boutons permis, puis l'ampoule du salon.
    await goTo(page, 'Écrans muraux');
    await page.getByRole('link', { name: 'Ajouter un écran mural' }).click();
    await page.getByLabel('Nom').fill('Tablette du salon');
    await page.getByLabel('Permettre des boutons de commande').check();
    await page.getByRole('button', { name: 'Ajouter un widget' }).click();
    const dialog = page.getByRole('dialog', { name: 'Ajouter un widget' });
    await dialog.getByText('Bouton', { exact: true }).click();
    const choice = dialog.getByRole('combobox', { name: 'Bouton' });
    await expect(choice.getByRole('option', { name: 'Maison · Home · Salon' })).toBeAttached({ timeout: 15_000 });
    // Jamais l'ajout d'une ampoule : il a un avertissement (il ouvre le réseau Zigbee).
    await expect(choice.getByRole('option', { name: /Ajouter une ampoule/ })).toHaveCount(0);
    await choice.selectOption({ label: 'Maison · Home · Salon' });
    await dialog.getByRole('button', { name: 'Ajouter' }).click();
    await expect(dialog).toBeHidden();
    // Un bouton sur l'écran : on ne peut plus retirer la permission.
    await expect(page.getByLabel('Permettre des boutons de commande')).toBeDisabled();
    await page.getByRole('button', { name: "Créer l'écran" }).click();
    const link = page.getByRole('dialog', { name: 'Relier « Tablette du salon »' });
    const code = (await link.getByText(/^[A-Z2-9]{4}-[A-Z2-9]{4}$/).textContent())!.trim();
    await link.getByRole('button', { name: 'Terminé' }).click();
    await expect(page.getByRole('listitem', { name: 'Tablette du salon' })).toContainText('1 bouton');

    const tablet = await browser.newContext(info.project.name === 'mobile'
      ? { viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true } : { viewport: { width: 1280, height: 800 } });
    const screen = await tablet.newPage();
    // Le code tapé à la main, comme dans un écran installé sur iPad : minuscules et espace au lieu du tiret.
    await screen.goto('/wall');
    await expect(screen.getByRole('heading', { name: "Cet écran n'est pas relié" })).toBeVisible();
    // Installé, il s'ouvre sur « /wall », à part de Kiwibi : la page annonce son propre manifeste.
    await expect(screen.locator('link[rel="manifest"]')).toHaveAttribute('href', 'manifest-wall.webmanifest');
    const manifest = await (await screen.request.get('/manifest-wall.webmanifest')).json();
    expect(manifest).toMatchObject({ start_url: '/wall', scope: '/wall', id: '/wall' });
    if (process.env['SHOTS']) {
      await screen.getByText("Installer l'écran sur cette tablette (plein écran sans barre)").click();
      await screen.screenshot({ path: `${process.env['SHOTS']}/wall-unlinked-${info.project.name}.png`, fullPage: true });
    }
    await screen.getByLabel("Code de l'écran").fill(code.toLowerCase().replace('-', ' '));
    await screen.getByRole('button', { name: 'Relier', exact: true }).click();
    const lamp = screen.getByRole('article').filter({ hasText: 'Salon' });
    await expect(lamp).toContainText('Allumée · 80 %', { timeout: 15_000 });
    await lamp.getByRole('switch', { name: 'Salon' }).uncheck();
    await expect(screen.getByRole('status')).toContainText('Envoyé : Salon : éteinte');
    await expect(lamp).toContainText('Éteinte', { timeout: 15_000 });
    if (process.env['SHOTS']) await screen.screenshot({ path: `${process.env['SHOTS']}/wall-buttons-${info.project.name}.png` });
    await tablet.close();
  } finally {
    unplug();
  }
});

test("une ambiance se lance et se remet comme avant depuis la tablette", async ({ page, browser }, info) => {
  test.slow();   // l'ampoule simulée répond après une seconde au moins
  const user = await signUp(page);
  const home = await user.addPlace('Maison');
  const gateway = await user.addDevice('Home', home.id);
  const unplug = plugIn(gateway, '../tools/Kiwibi.Simulator/contrat-ampoules.json');
  try {
    await page.goto(`/devices/${gateway.deviceId}`);
    await described(page);
    await user.addScene(home.id, 'Bonne nuit', 'moon', [{ deviceId: gateway.deviceId, type: 'light.on', data: { value: 'off', element: 'a4c138963672c25b' } }]);

    await goTo(page, 'Écrans muraux');
    await page.getByRole('link', { name: 'Ajouter un écran mural' }).click();
    await page.getByLabel('Nom').fill('Tablette du salon');
    const add = page.getByRole('button', { name: 'Ajouter un widget' });
    const dialog = page.getByRole('dialog', { name: 'Ajouter un widget' });
    await add.click();
    await expect(dialog.getByRole('radio', { name: /Ambiance/ })).toBeDisabled();
    await dialog.getByRole('button', { name: 'Annuler' }).click();
    await expect(dialog).toBeHidden();
    await page.getByLabel('Permettre des boutons de commande').check();
    await add.click();
    await dialog.getByText('Ambiance', { exact: true }).first().click();
    await dialog.getByRole('combobox', { name: 'Ambiance' }).selectOption({ label: 'Maison · Bonne nuit' });
    if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/mur-choix-${info.project.name}.png` });
    await dialog.getByRole('button', { name: 'Ajouter' }).click();
    await expect(dialog).toBeHidden();
    await expect(page.getByRole('listitem', { name: 'Ambiance : Bonne nuit' })).toContainText('Maison');
    await expect(page.getByLabel('Permettre des boutons de commande')).toBeDisabled();
    await page.getByRole('button', { name: "Créer l'écran" }).click();
    const link = page.getByRole('dialog', { name: 'Relier « Tablette du salon »' });
    const address = await link.getByLabel('Lien à ouvrir sur la tablette').inputValue();

    const tablet = await browser.newContext(info.project.name === 'mobile'
      ? { viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true } : { viewport: { width: 1180, height: 820 } });
    const screen = await tablet.newPage();
    await screen.goto(new URL(address).pathname + new URL(address).hash);
    const back = screen.getByRole('button', { name: '« Bonne nuit » : remettre comme avant' });
    await expect(screen.getByRole('button', { name: 'Lancer « Bonne nuit »' })).toBeVisible();
    await expect(back).toHaveCount(0);
    await screen.getByRole('button', { name: 'Lancer « Bonne nuit »' }).click();
    await expect(screen.getByRole('status')).toHaveText('Envoyé : Bonne nuit');
    await expect(back).toBeVisible();
    if (process.env['SHOTS']) await screen.screenshot({ path: `${process.env['SHOTS']}/mur-ambiance-${info.project.name}.png` });
    // Éteinte, puis rallumée : la fiche le dit.
    await link.getByRole('button', { name: 'Terminé' }).click();
    await page.goto('/dashboard');
    const lamp = page.getByRole('switch', { name: 'Salon : marche ou arrêt' });
    await expect(lamp).not.toBeChecked({ timeout: 15_000 });
    await back.click();
    await expect(screen.getByRole('status')).toHaveText('Envoyé : « Bonne nuit » : comme avant');
    await expect(back).toHaveCount(0);
    await expect(lamp).toBeChecked({ timeout: 15_000 });
    await tablet.close();
  } finally {
    unplug();
  }
});
