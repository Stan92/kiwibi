import { Page, expect, test } from '@playwright/test';
import { sandboxUrl } from '../playwright.config';
import { plugIn } from './kiwibi';

/**
 * Le bac à sable, de l'accueil à l'effacement. Sans e-mails réglés, le lien d'entrée est rendu à la page, qui le suit :
 * le parcours est celui d'un visiteur qui vient d'ouvrir son e-mail.
 */

// Créer un espace, relier ses quatre cartes et attendre qu'elles se décrivent prend du temps.
test.slow();

// La base des parcours est gardée d'une fois à l'autre, et le nombre d'espaces ouverts est limité : chacun efface le sien.
test.afterEach(async ({ page }) => {
  await page.request.delete(`${sandboxUrl}/api/space`).catch(() => undefined);
});

/** Un nouveau visiteur ouvre un espace et arrive sur sa page. */
async function openSpace(page: Page): Promise<void> {
  await page.goto(sandboxUrl);
  await expect(page.getByText('Votre espace dure 24 heures.')).toBeVisible();
  await page.getByLabel('Votre adresse e-mail').fill(`visiteur-${crypto.randomUUID()}@example.com`);
  await page.getByRole('button', { name: 'Recevoir mon lien' }).click();
  await expect(page).toHaveURL(`${sandboxUrl}/space`);
  await expect(page.getByRole('status').filter({ hasText: "Espace d'essai" })).toContainText(/effacé dans 23 h \d+ min/);
}

test("un visiteur ouvre un espace d'essai, voit ses cartes en ligne, entre dans Kiwibi et l'y efface", async ({ page }) => {
  await openSpace(page);
  const cards = page.getByRole('region', { name: 'Vos cartes virtuelles' });
  for (const name of ['Compagnon du salon', 'Montre', "Caméra de l'entrée", "Passerelle d'ampoules"]) await expect(cards).toContainText(name);
  // Le bac à sable annonce chaque changement : la page n'a rien à relire d'elle-même.
  await expect(cards.getByText('En ligne', { exact: true })).toHaveCount(4, { timeout: 60_000 });

  const opened = page.waitForEvent('popup');
  await page.getByRole('button', { name: 'Ouvrir Kiwibi' }).click();
  const kiwibi = await opened;
  const banner = kiwibi.getByRole('status').filter({ hasText: "Espace d'essai" });
  await expect(banner).toContainText('Il sera effacé le');
  await kiwibi.goto('/devices');
  await expect(kiwibi.getByText('Compagnon du salon').first()).toBeVisible();

  await kiwibi.getByRole('status').filter({ hasText: "Espace d'essai" }).getByRole('button', { name: 'Effacer maintenant' }).click();
  const dialog = kiwibi.getByRole('dialog');
  await dialog.getByRole('button', { name: 'Effacer maintenant' }).click();
  // Retour au bac à sable, qui a appris l'effacement par Kiwibi. Effacer tout un espace prend quelques secondes sur une machine chargée.
  await expect(kiwibi).toHaveURL(new RegExp(`^${sandboxUrl}`), { timeout: 15_000 });
  await expect(async () => {
    await kiwibi.reload();
    await expect(kiwibi.getByRole('button', { name: 'Recevoir mon lien' })).toBeVisible({ timeout: 2_000 });
  }).toPass({ timeout: 20_000 });
});

test('la fiche d\'une carte se touche comme la vraie, et Kiwibi le voit', async ({ page }, info) => {
  await openSpace(page);
  const cards = page.getByRole('region', { name: 'Vos cartes virtuelles' });
  await expect(cards.getByText('En ligne', { exact: true })).toHaveCount(4, { timeout: 60_000 });

  // Les ampoules de la passerelle, avec leur état.
  const gateway = page.getByRole('article', { name: "Passerelle d'ampoules" });
  await expect(gateway.getByText('Allumée, 80 %')).toBeVisible();
  await expect(gateway.getByText('Injoignable', { exact: true })).toBeVisible();

  // Une mesure réglée à la main.
  const display = page.getByRole('article', { name: 'Compagnon du salon' });
  const temperature = display.getByRole('slider', { name: 'Température' });
  const max = Number(await temperature.getAttribute('max'));
  await temperature.fill(String(max));
  // La mesure recommence aussitôt à varier un peu : 25,9 au lieu de 26 est juste aussi.
  await expect.poll(async () => parseFloat((await display.locator('output').first().innerText()).replace(',', '.'))).toBeGreaterThan(max - 0.6);
  // Un événement : rien ne doit échouer.
  await display.getByRole('button', { name: 'Fenêtre ouverte' }).click();
  await expect(display.getByRole('alert')).toHaveCount(0);

  await page.screenshot({ path: `test-results/sandbox-sheets-${info.project.name}.png`, fullPage: true });

  // Débranchée : elle passe hors ligne dans Kiwibi, sans recharger la page du bac à sable.
  const camera = page.getByRole('article', { name: "Caméra de l'entrée" });
  await camera.getByRole('button', { name: 'Débrancher' }).click();
  await expect(camera.getByText('Débranchée')).toBeVisible();
  await expect(camera.getByRole('button', { name: 'Redémarrer' })).toBeDisabled();

  const opened = page.waitForEvent('popup');
  await page.getByRole('button', { name: 'Ouvrir Kiwibi' }).click();
  const kiwibi = await opened;
  await expect(kiwibi.getByRole('status').filter({ hasText: "Espace d'essai" })).toBeVisible();
  await kiwibi.goto('/devices');
  await expect(kiwibi.getByText("Caméra de l'entrée").first()).toBeVisible();
  const row = kiwibi.getByRole('row').filter({ hasText: "Caméra de l'entrée" });
  await expect(row.getByText('Hors ligne').filter({ visible: true })).toBeVisible({ timeout: 40_000 });

  await camera.getByRole('button', { name: 'Rebrancher' }).click();
  await expect(camera.getByText('En ligne', { exact: true })).toBeVisible({ timeout: 30_000 });

  // Un plantage : la carte redémarre puis revient d'elle-même.
  const watch = page.getByRole('article', { name: 'Montre' });
  await watch.getByRole('button', { name: 'Faire planter' }).click();
  await expect(watch.getByText('En ligne', { exact: true })).toBeVisible({ timeout: 30_000 });
});

test("un visiteur efface son espace depuis le bac à sable", async ({ page }) => {
  await openSpace(page);
  await page.getByRole('button', { name: 'Effacer mon espace maintenant' }).click();
  const dialog = page.getByRole('dialog');
  await expect(dialog).toContainText('Rien ne pourra être récupéré.');
  await dialog.getByRole('button', { name: 'Effacer maintenant' }).click();
  await expect(dialog).toBeHidden();
  await expect(page).toHaveURL(`${sandboxUrl}/`);
  await expect(page.getByRole('button', { name: 'Recevoir mon lien' })).toBeVisible();
  // Le cookie ne mène plus à rien.
  await page.goto(`${sandboxUrl}/space`);
  await expect(page).toHaveURL(`${sandboxUrl}/`);
});

test("un lien d'entrée abîmé ne mène nulle part", async ({ page }) => {
  await page.goto(`${sandboxUrl}/enter#abime`);
  await expect(page.getByRole('alert')).toContainText('Ce lien n\'est plus valable.');
  await page.getByRole('link', { name: 'Demander un nouveau lien' }).click();
  await expect(page.getByLabel('Votre adresse e-mail')).toBeVisible();
});

test("« Ma carte » donne de quoi relier son programme, et son journal montre ce qui passe", async ({ page }, info) => {
  await openSpace(page);
  const mine = page.getByRole('region', { name: 'Ma carte' });
  await expect(mine.getByLabel('Code de connexion')).toHaveValue(/^mqtts:\/\//);
  await expect(mine.getByText("Rien encore : dès que votre programme se relie, ses messages s'affichent ici.")).toBeVisible();
  await mine.getByText('Identifiant et clé séparés').click();
  const deviceId = await mine.getByLabel('Identifiant', { exact: true }).inputValue();
  const key = await mine.getByLabel('Clé', { exact: true }).inputValue();

  // Le programme du développeur : ici le simulateur, qui se décrit avec un contrat.
  const unplug = plugIn({ deviceId, key }, '../tools/Kiwibi.Simulator/contrat-exemple.json');
  try {
    const journal = mine.locator('.kb-journal');
    await expect(journal).toContainText('Contrat', { timeout: 30_000 });
    await expect(journal).toContainText('Mesures', { timeout: 15_000 });
    await expect(journal).toContainText('Accusé de Kiwibi');
    if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/sandbox-ma-carte-${info.project.name}.png`, fullPage: true });
  } finally {
    unplug();
  }
});
