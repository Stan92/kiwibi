import { Page, expect, test } from '@playwright/test';
import { described, goTo, openJournal, openOrders, openTab, plugIn, signUp } from './kiwibi';

async function shot(page: Page, name: string) {
  if (!process.env['SHOTS']) return;
  await page.waitForTimeout(500);
  await page.screenshot({ path: `${process.env['SHOTS']}/${name}-${test.info().project.name}.png`, fullPage: true });
}

test("les ampoules d'une passerelle : allumer, choisir une couleur, renommer, retirer", async ({ page }) => {
  test.slow();   // chaque ordre attend la réponse de l'ampoule simulée, une seconde au moins
  const account = await signUp(page);
  const access = await account.addDevice('Home', (await account.addPlace('Maison')).id);
  const unplug = plugIn(access, '../tools/Kiwibi.Simulator/contrat-ampoules.json');
  try {
    await page.goto(`/devices/${access.deviceId}`);
    await described(page);
    await openOrders(page);
    // Une carte par ampoule ; « Ajouter une ampoule » est à côté du titre, et dit d'abord ce qu'elle fait.
    const lamps = page.getByRole('list', { name: 'Ampoules' });
    await page.getByRole('button', { name: 'Ajouter une ampoule' }).click();
    const adding = page.getByRole('dialog', { name: 'Ajouter une ampoule' });
    await expect(adding).toContainText('Ouvre le réseau Zigbee');
    await adding.getByRole('button', { name: 'Annuler' }).click();
    await expect(adding).toBeHidden();
    const salon = lamps.getByRole('listitem').filter({ hasText: 'Salon' });
    // Une ampoule sans nom est nommée par sa sorte et la fin de son identifiant.
    const lost = lamps.getByRole('listitem').filter({ hasText: 'Ampoule cd12' });
    await expect(salon).toContainText('Allumée · 80 %', { timeout: 15_000 });
    await expect(lost).toContainText('Injoignable');
    await shot(page, 'ampoules');

    // Éteindre, puis rallumer : la ligne suit ce que la carte annonce.
    const toggle = salon.getByRole('switch', { name: 'Allumée : Salon' });
    // Le nouvel état est montré d'avance, à confirmer par l'ampoule.
    await toggle.uncheck();
    await expect(salon).toContainText(/Éteinte.*à confirmer/);
    await expect(salon).not.toContainText('à confirmer', { timeout: 15_000 });
    await expect(salon).toContainText('Éteinte');
    await toggle.check();
    await expect(salon).toContainText(/Allumée.*à confirmer/);

    // Toutes d'un coup, sans attendre la réponse d'avant : l'extinction n'est pas dite faite pour autant.
    // Une ampoule injoignable est laissée de côté, un seul message dit la fin.
    const all = page.getByRole('group', { name: 'Toutes les ampoules' });
    const over = page.getByText('Toutes les ampoules : Éteindre');
    // La liste des commandes tarde : sans elle, rien ne dit que c'est fait, même si l'ampoule est encore notée éteinte.
    let release = () => {};
    const held = new Promise<void>((resolve) => (release = resolve));
    await page.route(/\/commands\?/, async (route) => {
      await held;
      await route.continue();
    });
    const posted = page.waitForResponse((r) => r.request().method() === 'POST' && r.url().endsWith('/commands'));
    await all.getByRole('button', { name: 'Tout éteindre' }).click();
    await posted;
    await page.waitForTimeout(400);
    expect(await over.count()).toBe(0);   // à cet instant : le message s'efface seul
    release();
    await expect(over).toBeVisible({ timeout: 20_000 });
    await page.unroute(/\/commands\?/);
    await expect(salon).toContainText('Éteinte');
    await expect(salon).not.toContainText('à confirmer');
    await expect(lost).not.toContainText('à confirmer');
    await shot(page, 'ampoules-toutes');
    await all.getByRole('button', { name: 'Tout allumer' }).click();
    await expect(page.getByText('Toutes les ampoules : Allumer')).toBeVisible({ timeout: 20_000 });
    await expect(salon).toContainText('Allumée');

    // La couleur : un rond, qui ouvre six teintes et le sélecteur du navigateur. Échap le referme.
    const tint = salon.getByRole('button', { name: 'Couleur : Salon, changer' });
    const palette = page.getByRole('dialog', { name: 'Couleur de Salon' });
    await tint.click();
    await expect(palette.getByLabel('Ou une autre')).toBeVisible();
    await shot(page, 'ampoules-couleur');
    await page.keyboard.press('Escape');
    await expect(palette).toBeHidden();
    await tint.click();
    await palette.getByRole('button', { name: 'Bleu' }).click();
    await expect(palette).toBeHidden();
    await expect(salon).toContainText('couleur', { timeout: 15_000 });
    // Le rond de l'ampoule prend sa couleur.
    await expect(salon.locator('.kb-bulb')).toHaveCSS('background-color', 'rgb(10, 132, 255)');

    // Le journal nomme l'ampoule.
    await openJournal(page, 'Commandes envoyées');
    // La couleur y est une pastille, nommée.
    const colored = page.getByRole('row').filter({ hasText: 'Salon · Couleur' }).first();
    await expect(colored).toContainText('Fait');
    await expect(colored.getByRole('img', { name: 'Bleu' })).toBeVisible();

    // Renommer, puis retirer : le menu de la ligne.
    await openOrders(page);
    await salon.getByRole('button', { name: 'Autres actions : Salon' }).click();
    await page.getByRole('button', { name: 'Renommer' }).click();
    const dialog = page.getByRole('dialog');
    await dialog.getByLabel('Nom').fill('Cuisine');
    await dialog.getByRole('button', { name: 'Renommer' }).click();
    await expect(dialog).toBeHidden();
    await expect(lamps.getByRole('listitem').filter({ hasText: 'Cuisine' })).toBeVisible({ timeout: 15_000 });

    await lost.getByRole('button', { name: 'Autres actions : Ampoule cd12' }).click();
    await page.getByRole('button', { name: 'Retirer' }).click();
    await expect(dialog).toContainText("L'ampoule sera oubliée par la passerelle.");
    await dialog.getByRole('button', { name: 'Retirer' }).click();
    await expect(dialog).toBeHidden();
    await expect(lost).toHaveCount(0, { timeout: 15_000 });

    // L'assistant connaît les noms des ampoules, pas leurs états.
    await openTab(page, 'Description');
    const panel = page.getByRole('tabpanel');
    await expect(panel.getByLabel('Garder « Noms des ampoules » pour moi')).not.toBeChecked();
    await expect(panel.getByLabel('Garder « États des ampoules » pour moi')).toBeChecked();
  } finally {
    unplug();
  }
});

test("une ampoule qui devient injoignable garde ses réglages, et sa carte sa hauteur", async ({ page }) => {
  test.slow();
  const account = await signUp(page);
  const access = await account.addDevice('Home', (await account.addPlace('Maison')).id);
  const unplug = plugIn(access, '../tools/Kiwibi.Simulator/contrat-ampoules.json');
  try {
    // La réponse du serveur, où « Salon » se perd puis revient, comme une ampoule en limite de portée.
    let reachable = true;
    await page.route(`**/api/devices/${access.deviceId}`, async (route) => {
      const response = await route.fetch();
      const device = await response.json();
      for (const element of device.elements ?? []) if (element.name === 'Salon') element.reachable = reachable;
      await route.fulfill({ response, json: device });
    });
    await page.goto(`/devices/${access.deviceId}`);
    await described(page);
    await openOrders(page);
    const salon = page.getByRole('list', { name: 'Ampoules' }).getByRole('listitem').filter({ hasText: 'Salon' });
    const brightness = salon.getByRole('slider').first();
    await expect(salon).toContainText('Allumée · 80 %', { timeout: 15_000 });
    await expect(brightness).toBeEnabled();
    const height = async () => (await salon.boundingBox())!.height;
    const before = await height();

    // La page se relit à chaque mesure reçue de la carte.
    reachable = false;
    await expect(salon.getByText('Injoignable')).toBeVisible({ timeout: 20_000 });
    await expect(brightness).toBeDisabled();
    expect(await height()).toBe(before);
    await shot(page, 'ampoule-injoignable');
    // Pourquoi, et quoi faire : dans son menu.
    await salon.getByRole('button', { name: 'Autres actions : Salon' }).click();
    await expect(page.getByText("coupée à l'interrupteur, ou trop loin")).toBeVisible();
    await page.keyboard.press('Escape');

    reachable = true;
    await expect(salon.getByText('Injoignable')).toBeHidden({ timeout: 20_000 });
    await expect(brightness).toBeEnabled();
    expect(await height()).toBe(before);
  } finally {
    unplug();
  }
});

test('un capteur que Kiwibi ne connaît pas se montre comme sa carte le décrit', async ({ page, browser }) => {
  test.slow();
  const account = await signUp(page);
  const home = await account.addPlace('Maison');
  const access = await account.addDevice('Portes', home.id);
  const unplug = plugIn(access, '../tools/Kiwibi.Simulator/contrat-portes.json');
  try {
    await page.goto(`/devices/${access.deviceId}`);
    await described(page);
    await openOrders(page);
    const doors = page.getByRole('list', { name: 'Portes' });
    const door = doors.getByRole('listitem').filter({ hasText: 'Salon' });
    // Son état en mots, l'icône de sa catégorie, et aucun interrupteur : une porte ne se commande pas.
    await expect(door).toContainText(/Ouverte.*Pile.85.%/, { timeout: 15_000 });
    await expect(door).not.toContainText('Pile à remplacer');
    await expect(door.locator('.kb-bulb i')).not.toHaveClass(/bulb/);
    await expect(door.getByRole('switch')).toHaveCount(0);
    await expect(doors).toContainText('pile vide, ou trop loin');
    await shot(page, 'portes');

    // Un ordre propre à cette carte, sans rien de prévu pour lui.
    await door.getByRole('button', { name: 'Haute' }).or(door.getByRole('radio', { name: 'Haute' })).first().click();
    await openJournal(page, 'Commandes envoyées');
    await expect(page.getByRole('tabpanel').filter({ hasText: 'Sensibilité' }).first()).toContainText('Haute', { timeout: 15_000 });

    // En favori sur l'accueil.
    await openOrders(page);
    await door.getByRole('button', { name: 'Autres actions : Salon' }).click();
    await page.getByRole('button', { name: 'Ajouter aux favoris' }).click();
    await expect(page.getByText('« Salon » ajouté aux favoris')).toBeVisible();
    await page.goto('/dashboard');
    await expect(page.getByRole('listitem', { name: 'Salon' })).toContainText(/Ouverte · Pile 85.%/, { timeout: 15_000 });
    await shot(page, 'portes-favori');

    // Sur un écran mural, où elle se lit seulement.
    await goTo(page, 'Écrans muraux');
    await page.getByRole('link', { name: 'Ajouter un écran mural' }).click();
    await page.getByLabel('Nom').fill("Tablette de l'entrée");
    await page.getByLabel('Permettre des boutons de commande').check();
    await page.getByRole('button', { name: 'Ajouter un widget' }).click();
    const dialog = page.getByRole('dialog', { name: 'Ajouter un widget' });
    await dialog.getByText('Bouton', { exact: true }).click();
    await dialog.getByRole('combobox', { name: 'Bouton' }).selectOption({ label: 'Maison · Portes · Salon' });
    await dialog.getByRole('button', { name: 'Ajouter' }).click();
    await page.getByRole('button', { name: "Créer l'écran" }).click();
    const link = page.getByRole('dialog', { name: "Relier « Tablette de l'entrée »" });
    const code = (await link.getByText(/^[A-Z2-9]{4}-[A-Z2-9]{4}$/).textContent())!.trim();
    const tablet = await browser.newContext({ viewport: { width: 1280, height: 800 } });
    const screen = await tablet.newPage();
    await screen.goto('/wall');
    await screen.getByLabel("Code de l'écran").fill(code);
    await screen.getByRole('button', { name: 'Relier', exact: true }).click();
    const tile = screen.getByRole('article').filter({ hasText: 'Salon' });
    await expect(tile).toContainText(/Ouverte · Pile 85.%/, { timeout: 15_000 });
    await expect(tile.getByRole('switch')).toHaveCount(0);
    await shot(screen, 'portes-mur');
    await tablet.close();
  } finally {
    unplug();
  }
});
