import { expect, test } from '@playwright/test';
import { addThing, choose, openOrders, openTab, password, signUp, startBox } from './kiwibi';

test('une machine Modbus se trouve, se décrit et donne ses mesures', async ({ page }, info) => {
  test.slow();
  const shot = async (name: string) => {
    if (!process.env['SHOTS']) return;
    await page.waitForTimeout(300); // la fin des transitions
    await page.screenshot({ path: `${process.env['SHOTS']}/machine-${name}-${info.project.name}.png`, fullPage: true });
  };
  const user = await signUp(page);
  const place = await user.addPlace('Atelier');
  const card = await user.addDevice('Boîtier', place.id);
  const box = startBox(card.connection!, 5600 + info.workerIndex);
  try {
    await page.goto('/devices');
    await expect(page.getByRole('region', { name: 'Liste des appareils' })).toContainText('En ligne', { timeout: 30_000 });
    await page.reload(); // le choix « machine » vient avec le premier boîtier

    // Trouvé dans le catalogue, son modèle est déjà choisi : il ne reste que le boîtier à dire.
    await page.getByRole('button', { name: 'Ajouter', exact: true }).click();
    await page.getByRole('dialog').getByRole('searchbox').fill('xy-md02');
    await page.getByRole('dialog').getByRole('button', { name: /XY-MD02/ }).click();
    await page.getByRole('button', { name: /^Boîtier/ }).click();
    await expect(page.getByRole('region', { name: 'Ses valeurs' })).toContainText('°C', { timeout: 15_000 });
    await page.goto('/devices');

    await addThing(page, 'Une machine Modbus');
    await expect(page).toHaveURL(/\/machines\/new$/);
    await shot('boitier');
    await page.getByRole('button', { name: /^Boîtier/ }).click();

    // Un modèle connu apporte ses valeurs, lues aussitôt sur la machine.
    await page.getByLabel('Son nom dans Kiwibi').fill('Chambre froide');
    await page.getByRole('searchbox').fill('xy-md02');
    await shot('modele');
    await page.getByRole('button', { name: /XY-MD02/ }).first().click();
    const values = page.getByRole('region', { name: 'Ses valeurs' });
    await expect(values).toContainText('°C', { timeout: 15_000 });
    await expect(page.getByText('La machine répond.')).toBeVisible();
    await shot('valeurs');

    // Une autre adresse : personne. On la cherche à la place de la personne.
    await page.getByLabel('Son adresse', { exact: true }).fill('9');
    await page.getByLabel('Son adresse', { exact: true }).press('Tab');
    await expect(page.getByRole('alert')).toContainText('La machine ne répond pas.', { timeout: 15_000 });
    await shot('muette');
    await page.getByRole('button', { name: 'Chercher son adresse' }).click();
    await page.getByRole('button', { name: 'Adresse 1' }).click({ timeout: 30_000 });
    await expect(page.getByText('La machine répond.')).toBeVisible({ timeout: 15_000 });

    // Explorer : ce qui bouge monte en tête.
    await page.getByRole('button', { name: /^Explorer la machine/ }).click();
    const cells = page.getByRole('region', { name: 'Les cases qui répondent' });
    await expect(cells.getByText('elle bouge').first()).toBeVisible({ timeout: 30_000 });
    await expect(cells.getByRole('listitem').first()).toContainText('Peut-être');
    await shot('explorer');
    await cells.getByRole('button', { name: /^C'est quoi, la case 2 / }).click();
    await page.getByLabel('Que dit-elle ?').selectOption({ label: 'Humidité' });
    await page.getByRole('button', { name: 'Lire maintenant' }).click();
    const answers = page.getByRole('region', { name: 'Ce que la machine répond' });
    await expect(answers).toContainText('%', { timeout: 15_000 });
    await shot('lire');
    await page.getByRole('button', { name: 'Ses valeurs' }).or(page.getByRole('button', { name: 'Explorer la machine' })).first().click();
    await page.getByRole('button', { name: 'Ses valeurs' }).click();

    await page.getByLabel('Lire la machine').selectOption({ label: 'Toutes les 5 secondes' });
    await page.getByRole('button', { name: 'Enregistrer' }).click();
    await expect(page).toHaveURL(/\/devices\/[^/]+$/, { timeout: 15_000 });
    const head = page.getByRole('region', { name: 'Appareil', exact: true });
    await expect(head).toContainText('En ligne', { timeout: 30_000 });
    await expect(head).toContainText('°C', { timeout: 15_000 });
    await openTab(page, 'Mesures');
    await expect(page.getByText('Si Internet est coupé, ce boîtier garde 28 heures de mesures.')).toBeVisible({ timeout: 15_000 });
    await shot('appareil');

    // Ses valeurs se changent ; sa clé ne se montre pas.
    await head.getByRole('button', { name: /^Autres actions/ }).click();
    const menu = page.locator('.dropdown-menu').filter({ visible: true });
    await expect(menu).toContainText('Changer de boîtier');
    await expect(menu).not.toContainText('clé');
    await page.keyboard.press('Escape');
    await choose(head, 'Ses valeurs');
    await expect(page.getByLabel('Lire la machine')).toHaveValue('5');
    await page.getByRole('link', { name: 'Sa page' }).first().click();

    // La commander : trois accords, puis un réglage avec ses limites.
    await choose(head, 'La commander');
    await shot('accords');
    await page.getByRole('button', { name: 'Permettre de la commander' }).click();
    const consent = page.getByRole('dialog');
    await consent.getByLabel('Votre mot de passe Kiwibi').fill(password);
    await consent.getByRole('checkbox').check();
    await consent.getByRole('button', { name: 'Permettre', exact: true }).click();
    await expect(consent).toBeHidden({ timeout: 15_000 });
    await page.getByRole('region', { name: 'Proposées par sa fiche' }).getByRole('button', { name: /Temperature correction/i }).click();
    await expect(page.getByText('en ce moment')).toBeVisible({ timeout: 15_000 });
    await page.getByLabel('Son nom', { exact: true }).fill('Correction');
    await expect(page.getByLabel('Jamais au-dessus de')).toHaveValue('1');
    await shot('limites');
    await page.getByRole('button', { name: 'Ajouter', exact: true }).click();
    const orders = page.getByRole('region', { name: 'Ses commandes' });
    await expect(orders).toContainText('De -1 à 1', { timeout: 15_000 });

    // Un autre, trouvé d'après la notice.
    await orders.getByRole('button', { name: 'Ajouter une commande' }).click();
    await page.getByLabel('Son nom', { exact: true }).fill('Pompe');
    await page.getByLabel('Son numéro dans la notice').fill('0');
    await page.getByRole('button', { name: 'Lire maintenant' }).click();
    await page.getByRole('button', { name: /contact 0/ }).click({ timeout: 15_000 });
    await shot('commande');
    await page.getByRole('button', { name: 'Ajouter', exact: true }).click();
    await expect(orders).toContainText('Pompe', { timeout: 15_000 });
    await shot('commandes');

    // Sur sa page : à confirmer, puis « fait » quand la machine l'a gardé.
    await page.getByRole('link', { name: 'Sa page' }).first().click();
    await openOrders(page);
    const pump = page.getByRole('switch', { name: 'Pompe' });
    await expect(pump).not.toBeChecked({ timeout: 15_000 });
    await shot('piloter');
    await pump.click();
    const sure = page.getByRole('dialog');
    await expect(sure).toContainText("personne n'y travaille");
    await sure.getByRole('button', { name: 'Pompe' }).click();
    await expect(sure).toBeHidden({ timeout: 15_000 });
    await expect(pump).toBeChecked({ timeout: 20_000 });

    // Débranchée, elle le dit elle-même.
    box.unplug();
    await expect(page.getByText('Elle ne répond plus au boîtier qui la lit.')).toBeVisible({ timeout: 60_000 });
    await shot('debranchee');
  } finally {
    box.stop();
  }
});
