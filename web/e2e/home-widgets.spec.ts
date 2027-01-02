import { Locator, Page, expect, test } from '@playwright/test';
import { plugIn, signUp } from './kiwibi';

async function shot(page: Page, name: string) {
  if (!process.env['SHOTS']) return;
  await page.waitForTimeout(700);
  await page.screenshot({ path: `${process.env['SHOTS']}/${name}-${test.info().project.name}.png`, fullPage: !name.includes('fenetre') });
}

/** Ce qu'une personne lit : sans les espaces insécables. */
const names = (page: Page) => page.locator('.kb-board > li').evaluateAll((items) => items.map((i) => i.getAttribute('aria-label')!.replaceAll(/[\u00a0\u202f]/g, ' ')));

/** Aucun vide : la surface des widgets, et les écarts entre eux, font celle de la grille. */
const gaps = (page: Page) => page.locator('.kb-board').evaluate((board) => {
  const space = parseFloat(getComputedStyle(board).gap);
  const own = [...board.children].reduce((sum, one) => { const r = one.getBoundingClientRect(); return sum + (r.width + space) * (r.height + space); }, 0);
  const all = board.getBoundingClientRect();
  return Math.round(Math.abs(1 - own / ((all.width + space) * (all.height + space))) * 1000);
});

/** La carte de l'accueil se déplace et se zoome, sans retenir la page : deux doigts sur un téléphone, la molette après un clic. */
async function moveMap(page: Page, map: Locator, mobile: boolean) {
  await expect(map.getByRole('button', { name: 'Plein écran' })).toBeVisible();
  // Les deux appareils du lieu sont au même endroit : un seul groupe, une fois l'ancien dessin effacé.
  await expect(map.locator('.kb-cluster')).toHaveCount(1);
  await expect(map.locator('.kb-cluster')).toHaveText(/^2/);
  await map.evaluate((one) => one.scrollIntoView({ block: 'center' }));
  await page.waitForTimeout(300);
  const box = (await map.boundingBox())!;
  const [x, y] = [box.x + box.width / 3, box.y + box.height * 0.7];
  // Où est le lieu dans le cadre, et où en est la page.
  const seen = () => map.evaluate((one) => {
    const [frame, pin] = [one.getBoundingClientRect(), one.querySelector('.kb-cluster')!.getBoundingClientRect()];
    return { left: Math.round(pin.left - frame.left), top: Math.round(pin.top - frame.top), page: Math.round(scrollY) };
  });
  const before = await seen();
  const zoomed = () => expect.poll(async () => { const now = await seen(); return Math.abs(now.left - before.left) + Math.abs(now.top - before.top); }).toBeGreaterThan(15);

  if (!mobile) {
    await page.mouse.move(x, y);
    await page.mouse.wheel(0, -60);
    await expect.poll(async () => (await seen()).page).not.toBe(before.page);
    await map.evaluate((one) => one.scrollIntoView({ block: 'center' }));
    await page.waitForTimeout(300);
    await page.mouse.move(x, y);
    await page.mouse.down();
    await page.mouse.move(x + 60, y - 20, { steps: 6 });
    await page.mouse.up();
    await zoomed();
    // Touchée : la molette est pour la carte, et la page ne bouge plus.
    const { page: at } = await seen();
    await page.mouse.wheel(0, -200);
    await page.waitForTimeout(600);
    expect((await seen()).page).toBe(at);
    return;
  }
  const finger = await page.context().newCDPSession(page);
  const touch = (type: 'touchStart' | 'touchMove' | 'touchEnd', ...points: [number, number][]) =>
    finger.send('Input.dispatchTouchEvent', { type, touchPoints: points.map(([px, py], id) => ({ x: px, y: py, id })) });
  await touch('touchStart', [x, y]);
  for (let step = 1; step <= 8; step++) await touch('touchMove', [x, y - step * 10]);
  await touch('touchEnd');
  await expect.poll(async () => (await seen()).page).not.toBe(before.page);
  expect((await seen()).left).toBe(before.left);
  await map.evaluate((one) => one.scrollIntoView({ block: 'center' }));
  await page.waitForTimeout(600);
  const { page: at } = await seen();
  await touch('touchStart', [x, y], [x + 60, y]);
  for (let step = 1; step <= 8; step++) await touch('touchMove', [x + step * 5, y - step * 5], [x + 60 + step * 5, y - step * 5]);
  await touch('touchEnd');
  await zoomed();
  expect((await seen()).page).toBe(at);
}

test("chacun compose son accueil : choisir, déplacer, changer de taille, et revenir à celui d'origine", async ({ page }) => {
  test.slow();   // la carte se branche avant de mesurer
  const user = await signUp(page);
  const place = await user.addPlace('Maison', { latitude: 48.85, longitude: 2.35 });
  const lamp = await user.addDevice('Lampe', place.id, (await user.addRoom('Salon', place.id)).id);
  const gateway = await user.addDevice('Passerelle', place.id);
  const unplug = [plugIn(lamp), plugIn(gateway, '../tools/Kiwibi.Simulator/contrat-ampoules.json')];
  const dialog = page.getByRole('dialog');
  const customize = page.getByRole('button', { name: 'Personnaliser' });
  try {
    for (const type of ['switch', 'notify', 'reboot']) await expect(async () => void (await user.addFavorite(lamp.deviceId, type))).toPass({ timeout: 30_000 });
    for (const [name, icon] of [['Bonne nuit', 'moon'], ['Soirée film', 'film']]) await user.addScene(place.id, name, icon, [{ deviceId: lamp.deviceId, type: 'switch', data: { state: 'on' } }]);
    await page.goto('/dashboard');
    const switches = page.getByRole('listitem', { name: 'Lampe : Marche ou arrêt' });
    await expect(switches.getByRole('switch')).toBeEnabled({ timeout: 30_000 });
    await expect.poll(() => names(page)).toEqual(['Bonne nuit', 'Soirée film', 'Lampe : Marche ou arrêt', 'Lampe : Message', 'Lampe : Redémarrer', 'Salon', 'Sans affectation', "Aujourd'hui"]);
    expect(await gaps(page)).toBeLessThan(5);
    await expect(page.getByRole('list', { name: 'Couleurs des widgets' }).getByRole('listitem')).toHaveText(['Maison et ambiances', 'Appareils', 'Pièces', 'Informations']);
    await shot(page, 'widgets-origine');

    // Un message est trop haut pour un widget : il s'ouvre dans une fenêtre, qui se ferme une fois l'ordre parti.
    await page.getByRole('button', { name: 'Message…' }).click();
    await dialog.getByLabel('Message à afficher').fill('Bonjour');
    await dialog.getByRole('button', { name: 'Envoyer' }).click();
    await expect(dialog).toBeHidden();

    // Au clavier, puis annulé : rien n'est gardé.
    await customize.click();
    await expect(page.getByText('Toujours en haut, pour ne jamais manquer une alerte')).toBeVisible();
    expect(await gaps(page)).toBeLessThan(5);
    const grip = (name: string) => page.getByRole('button', { name: new RegExp(`^Déplacer «\\s${name}\\s»`) });
    await grip('Salon').press('ArrowLeft');
    await expect(grip('Salon')).toBeFocused();
    await expect(page.getByRole('button', { name: /^Déplacer «\sSalon\s», place 5 sur 8/ })).toBeVisible();
    await page.getByRole('button', { name: 'Annuler' }).click();
    await expect.poll(async () => (await names(page)).indexOf('Salon')).toBe(5);

    // Par la poignée : les pointillés disent où il ira.
    await customize.click();
    await grip('Soirée film').scrollIntoViewIfNeeded();
    const from = (await grip('Soirée film').boundingBox())!;
    const to = (await page.getByRole('listitem', { name: 'Lampe : Marche ou arrêt' }).boundingBox())!;
    await page.mouse.move(from.x + from.width / 2, from.y + from.height / 2);
    await page.mouse.down();
    await page.mouse.move(to.x + to.width / 2, to.y + to.height / 2, { steps: 12 });
    await expect(page.getByText('Soirée film ira ici')).toBeVisible();
    await shot(page, 'widgets-glisser');
    await page.mouse.up();
    await expect.poll(async () => (await names(page)).slice(0, 3)).toEqual(['Bonne nuit', 'Lampe : Marche ou arrêt', 'Soirée film']);

    // Choisir : un favori en moins, et son groupe n'est plus suivi ; une mesure, sa courbe, la carte et la météo.
    await page.getByRole('button', { name: 'Choisir les widgets' }).click();
    const favorites = dialog.getByRole('group', { name: 'Mes favoris' });
    await expect(favorites.getByRole('switch', { name: 'Tous, et les prochains' })).toBeChecked();
    await favorites.getByRole('checkbox', { name: /Redémarrer/ }).uncheck();
    await expect(favorites.getByRole('switch')).not.toBeChecked();
    await expect(favorites).toContainText('2 sur 3');
    await shot(page, 'widgets-fenetre');
    const see = dialog.getByRole('group', { name: 'À voir' });
    await see.getByRole('checkbox', { name: /La carte/ }).check();
    await see.getByRole('checkbox', { name: /Météo/ }).check();
    for (const look of ['En grand', 'La courbe, sur 24 heures']) {
      await see.getByRole('button', { name: 'Ajouter une mesure' }).click();
      // Rien de choisi la première fois ; la seconde, le même appareil est proposé.
      if (look === 'En grand') {
        await dialog.getByRole('button', { name: 'Ajouter' }).click();
        await expect(dialog.getByRole('alert')).toContainText('Choisissez un appareil et sa mesure.');
      }
      await dialog.getByLabel('Appareil').selectOption({ label: 'Salon, Maison · Lampe' });
      await dialog.getByLabel('Mesure', { exact: true }).selectOption({ label: 'Température' });
      await dialog.getByRole('button', { name: look }).click();
      await shot(page, 'widgets-fenetre-mesure');
      await dialog.getByRole('button', { name: 'Ajouter' }).click();
    }
    await expect(dialog.getByRole('status')).toHaveText('11 widgets sur votre accueil');
    await dialog.getByRole('button', { name: "C'est bon" }).click();
    await expect(dialog).toBeHidden();

    // Une autre taille, et un widget retiré par son menu.
    const menu = async (name: string, gesture: string) => {
      await page.getByRole('button', { name: new RegExp(`^Taille de «\\s${name}\\s»`) }).click();
      await page.locator('.dropdown-menu').filter({ visible: true }).getByRole('button', { name: gesture }).click();
    };
    await menu('Bonne nuit', 'Large');
    await menu('Sans affectation', 'Retirer de mon accueil');
    await shot(page, 'widgets-personnaliser');
    await page.getByRole('button', { name: 'Terminé' }).click();
    await expect(customize).toBeVisible();
    const composed = ['Bonne nuit', 'Lampe : Marche ou arrêt', 'Soirée film', 'Lampe : Message', 'Salon', "Aujourd'hui", 'La carte', 'Météo', 'Lampe · Température', 'Lampe · Température'];
    await page.reload();
    await expect.poll(async () => (await names(page)).sort()).toEqual([...composed].sort());
    expect(await gaps(page)).toBeLessThan(5);
    // Ce qui se lit ou se dessine attend d'être à l'écran.
    for (const tile of await page.locator('.kb-board > li').all()) await tile.scrollIntoViewIfNeeded();
    await moveMap(page, page.getByRole('group', { name: /^La carte de mes lieux\. Maison/ }), test.info().project.name === 'mobile');
    await expect(page.locator('.kb-tile.chart svg')).toBeVisible();
    await expect(page.locator('.kb-tile.value')).toContainText('°C');
    await shot(page, 'widgets-compose');

    // Une ambiance créée pendant que l'on choisit arrive aussitôt parmi les autres.
    await customize.click();
    await page.getByRole('button', { name: 'Choisir les widgets' }).click();
    await dialog.getByRole('group', { name: 'Mes ambiances' }).getByRole('button', { name: 'Créer une ambiance' }).click();
    await expect(page.getByRole('button', { name: "C'est bon" })).toBeHidden();
    await dialog.getByRole('checkbox', { name: /^Salon/ }).check();
    await dialog.getByRole('button', { name: 'Continuer' }).click();
    await dialog.getByLabel('Nom').fill('Fête');
    await dialog.getByRole('button', { name: 'Enregistrer', exact: true }).click();
    await expect(dialog.getByRole('checkbox', { name: /Fête/ })).toBeChecked();
    await dialog.getByRole('button', { name: "C'est bon" }).click();

    await page.getByRole('button', { name: "Revenir à l'accueil d'origine" }).click();
    await page.getByRole('button', { name: 'Terminé' }).click();
    await expect(customize).toBeVisible();
    await page.reload();
    await expect.poll(() => names(page)).toEqual(['Bonne nuit', 'Soirée film', 'Fête', 'Lampe : Marche ou arrêt', 'Lampe : Message', 'Lampe : Redémarrer', 'Salon', 'Sans affectation', "Aujourd'hui"]);
  } finally {
    unplug.forEach((stop) => stop());
  }
});

test("un favori ajouté ensuite arrive seul sur l'accueil, et le raccourci de l'icône y mène", async ({ page }) => {
  test.slow();
  const user = await signUp(page);
  const lamp = await user.addDevice('Lampe', (await user.addPlace('Maison')).id);
  const unplug = plugIn(lamp);
  try {
    await page.goto('/dashboard');
    await page.getByRole('button', { name: 'Personnaliser' }).click({ timeout: 30_000 });
    await page.getByRole('button', { name: 'Choisir les widgets' }).click();
    const dialog = page.getByRole('dialog');
    await dialog.getByRole('group', { name: 'Mes pièces' }).getByRole('switch').uncheck();
    await expect(dialog.getByRole('group', { name: 'Mes favoris' })).toContainText('Aucun favori pour le moment');
    await dialog.getByRole('button', { name: "C'est bon" }).click();
    await page.getByRole('button', { name: 'Terminé' }).click();
    await expect(page.getByRole('button', { name: 'Personnaliser' })).toBeVisible();
    await expect(async () => void (await user.addFavorite(lamp.deviceId, 'switch'))).toPass({ timeout: 30_000 });

    // « Tous, et les prochains » est resté allumé pour les favoris : celui-ci arrive seul.
    await page.goto('/dashboard#favoris');
    await expect(page.getByRole('listitem', { name: 'Lampe : Marche ou arrêt' })).toBeInViewport();
  } finally {
    unplug();
  }
});
