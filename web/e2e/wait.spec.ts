import { Page, expect, test } from '@playwright/test';
import { addKey, answer, openIdea, openOrders, plugIn, signUp } from './kiwibi';

const shot = async (page: Page, name: string) => {
  if (!process.env['SHOTS']) return;
  await page.waitForTimeout(400);
  await page.screenshot({ path: `${process.env['SHOTS']}/${name}-${test.info().project.name}.png`, fullPage: true });
};
const narrow = (page: Page) => page.evaluate(() => document.documentElement.scrollWidth - innerWidth);

test('lumière au passage : attendre, arrêter, essayer, puis savoir pourquoi rien n’est parti', async ({ page }) => {
  test.slow();   // les cartes se branchent, et chaque départ attend un passage de Kiwibi
  const user = await signUp(page);
  const home = (await user.addPlace('Maison')).id;
  const [camera, lamp] = [await user.addDevice('Caméra', home), await user.addDevice('Lampe', home)];
  const unplug = [plugIn(camera, undefined, true), plugIn(lamp)];
  /** La caméra simulée voit une personne à chaque photo demandée. */
  let seen = 0;
  const passing = async () => {
    await page.goto(`/devices/${camera.deviceId}`);
    await expect(async () => {
      await openOrders(page);
      await page.getByRole('button', { name: 'Prendre une photo', exact: true }).click({ timeout: 2_000 });
    }).toPass({ timeout: 30_000 });
    await expect(page.getByRole('tab', { name: `Photos ${++seen}` })).toBeVisible({ timeout: 15_000 });
  };
  try {
    await passing();
    // L'idée vient quand une carte a signalé un passage ; le détecteur est alors déjà choisi.
    const dialog = await openIdea(page, 'Lumière au passage');
    await expect(answer(dialog, 'Quel détecteur ?')).toHaveText('Caméra (Maison)');
    await dialog.getByRole('group', { name: 'Quelle lampe ou prise ?' }).getByRole('button', { name: 'Lampe (Maison)' }).click();
    await expect(answer(dialog, "L'éteindre ensuite ?")).toHaveText('Après 5 minutes');
    // Sans position, Kiwibi ne sait pas quand il fait nuit : pas proposé d'office.
    await expect(page.getByRole('switch', { name: 'Seulement quand il fait nuit' })).not.toBeChecked();
    await dialog.getByRole('button', { name: 'Suivant' }).click();
    await expect(page.getByText(/alors Lampe.*; puis, 5 minutes plus tard\s: Lampe/)).toBeVisible();
    expect(await narrow(page)).toBeLessThanOrEqual(0);
    await shot(page, 'recette-passage');
    await page.getByRole('button', { name: 'Activer' }).click();
    await expect(page.getByText("C'est actif.")).toBeVisible();

    await passing();
    await page.goto('/automations');
    const now = page.getByRole('region', { name: 'En ce moment' });
    await expect(now.getByRole('listitem', { name: 'Lumière au passage' })).toContainText(/Dans [45] minutes\s: Lampe/, { timeout: 30_000 });
    expect(await narrow(page)).toBeLessThanOrEqual(0);
    await shot(page, 'attente-en-cours');
    await now.getByRole('button', { name: 'Arrêter Lumière au passage' }).click();
    await expect(page.getByText('Arrêté : la suite ne partira pas.')).toBeVisible();
    await expect(now).toBeHidden();
    const row = page.getByRole('listitem', { name: 'Lumière au passage' });
    await expect(row).toContainText("arrêté pendant l'attente");

    // Ce qui s'est passé : une phrase, puis le détail en la touchant.
    await row.getByRole('link', { name: 'Lumière au passage' }).click();
    const runs = page.getByRole('region', { name: "Ce qui s'est passé" });
    await runs.getByRole('button', { name: /Arrêté pendant l'attente/ }).click();
    await expect(runs.getByRole('listitem').filter({ hasText: 'Attendre 5 minutes' }).last()).toContainText("Arrêté ici : la suite n'est pas partie");
    await shot(page, 'journal-arrete');

    // L'attente se règle, et doit avoir une suite.
    const flow = page.getByRole('region', { name: 'Réglage du scénario' });
    const wait = page.getByRole('region', { name: 'Attendre' });
    await flow.getByRole('button', { name: /^Attendre 5 minutes/ }).click();
    await expect(wait.getByRole('button', { name: '5 minutes' })).toHaveAttribute('aria-pressed', 'true');
    await shot(page, 'attendre');
    await wait.getByRole('button', { name: 'Autre…' }).click();
    await wait.getByLabel('Durée (minutes)').fill('');
    await expect(flow.getByText('À compléter : une étape.')).toBeVisible();
    await wait.getByLabel('Durée (minutes)').fill('90');
    await wait.getByRole('button', { name: 'OK' }).click();
    await expect(flow.getByRole('status')).toContainText('puis, 1 h 30 plus tard');
    await flow.getByRole('button', { name: /^Puis/ }).click();
    await page.getByRole('button', { name: 'Retirer' }).click();
    await expect(flow.getByText("À compléter : la suite, après l'attente.")).toBeVisible();
    await shot(page, 'attendre-sans-suite');
    await flow.getByRole('button', { name: /^Et ensuite\s\?/ }).click();
    await page.getByRole('region', { name: 'Ajouter une étape' }).getByRole('button', { name: "Prévenir quelqu'un" }).click();
    await page.getByLabel('Message', { exact: true }).fill('Quelqu’un est passé');
    await page.getByRole('button', { name: 'OK' }).click();

    // Essayer dit ce qui arriverait, sans rien envoyer.
    const trial = page.getByRole('region', { name: 'Si cela arrivait maintenant' });
    await flow.getByRole('button', { name: 'Essayer' }).click();
    await expect(trial.getByRole('status')).toContainText('Tout partirait');
    await expect(trial).toContainText("Rien n'a été envoyé.");
    await shot(page, 'essai-oui');
    await trial.getByRole('button', { name: 'OK' }).click();

    // Seulement les autres jours : aujourd'hui, il ne part pas, et le dit.
    await flow.getByRole('button', { name: 'Ajouter une étape ici' }).first().click();
    await page.getByRole('region', { name: 'Ajouter une étape' }).getByRole('button', { name: 'Seulement si…' }).click();
    const days = page.getByRole('region', { name: 'Seulement si' }).getByRole('group', { name: 'Jours' }).getByRole('button');
    await days.nth(await page.evaluate(() => (new Date().getDay() + 6) % 7)).click();
    await page.getByRole('button', { name: 'OK' }).click();
    await flow.getByRole('button', { name: 'Essayer' }).click();
    await expect(trial.getByRole('status')).toContainText("Rien ne partirait");
    await expect(trial.getByRole('status')).toContainText("Aujourd'hui n'est pas un des jours choisis.");
    expect(await narrow(page)).toBeLessThanOrEqual(0);
    await shot(page, 'essai-non');
    if (process.env['SHOTS']) {
      await page.evaluate(() => document.documentElement.setAttribute('data-bs-theme', 'dark'));
      await shot(page, 'essai-non-sombre');
      await page.evaluate(() => document.documentElement.removeAttribute('data-bs-theme'));
    }
    await trial.getByRole('button', { name: 'OK' }).click();
    await flow.getByRole('button', { name: 'Enregistrer' }).click();
    await expect(row).toBeVisible();

    await addKey(page, 'sk-essai-valide-0123456789wxyz');
    await passing();
    await page.goto('/automations');
    await expect(row).toContainText(/Pas parti le .*\s: ce n'était pas un jour choisi/, { timeout: 30_000 });
    await shot(page, 'pas-parti-liste');
    await row.getByRole('link', { name: 'Lumière au passage' }).click();
    await runs.getByRole('button', { name: /^Pas parti\s: ce n'était pas un jour choisi/ }).click();
    await shot(page, 'journal-pas-parti');
    // Avec une clé d'IA seulement : la question est déjà écrite.
    await runs.getByRole('button', { name: 'Demander à Kiwa' }).click();
    const panel = page.getByRole('region', { name: 'Assistant' });
    await panel.getByRole('button', { name: "J'ai compris" }).click();
    await expect(panel).toContainText(/Pourquoi le scénario «\sLumière au passage\s» n'est-il pas parti le/);
  } finally {
    unplug.forEach((stop) => stop());
  }
});
