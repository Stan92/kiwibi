import { Page, expect, test } from '@playwright/test';
import { addKey, choose, openRule, plugIn, setTime, signUp } from './kiwibi';

const shot = async (page: Page, name: string) => {
  if (!process.env['SHOTS']) return;
  await page.waitForTimeout(400);
  await page.screenshot({ path: `${process.env['SHOTS']}/${name}-${test.info().project.name}.png`, fullPage: true });
};
const narrow = (page: Page) => page.evaluate(() => document.documentElement.scrollWidth - innerWidth);

test('les lumières d’une pièce, à une heure et dans un scénario, jusqu’à sa suppression', async ({ page }) => {
  test.slow();   // la passerelle se branche
  const user = await signUp(page);
  const home = (await user.addPlace('Maison')).id;
  const living = (await user.addRoom('Salon', home)).id;
  await user.addRoom('Garage', home);
  const [gateway, sensor] = [await user.addDevice('Passerelle', home, living), await user.addDevice('Capteur', home)];
  const unplug = [plugIn(gateway, '../tools/Kiwibi.Simulator/contrat-ampoules.json'), plugIn(sensor)];
  const dialog = page.getByRole('dialog');
  const which = (at: Page | typeof dialog) => at.getByRole('group', { name: 'Les lumières de quelle pièce ?' });
  try {
    await user.putObjects(gateway.deviceId, living);
    // À une heure : la pièce est proposée d'abord, avec ses lumières d'aujourd'hui.
    await expect(async () => {
      await page.goto('/automations?tab=schedules');
      await page.getByRole('button', { name: 'Programmer une commande' }).click({ timeout: 2_000 });
      await expect(which(dialog).getByRole('button', { name: 'Salon', exact: true })).toBeEnabled({ timeout: 2_000 });
    }).toPass({ timeout: 40_000 });
    await expect(which(dialog).getByRole('button', { name: /^Garage/ })).toBeDisabled();
    await which(dialog).getByRole('button', { name: 'Salon', exact: true }).click();
    await expect(dialog.getByRole('status').filter({ hasText: "2 lumières aujourd'hui" })).toContainText('Ampoule cd12');
    await dialog.getByRole('button', { name: 'Éteindre' }).click();
    await setTime(dialog.getByRole('group', { name: 'Heure' }), '23:00');
    await shot(page, 'piece-programmer');
    await dialog.getByRole('button', { name: 'Programmer', exact: true }).click();
    await expect(dialog).toBeHidden();

    // Elle se retrouve dans la liste et se change sur place ; le calendrier la montre.
    await page.goto('/automations?tab=schedules');
    const row = page.getByRole('listitem').filter({ hasText: 'Éteindre les lumières : Salon' });
    await expect(row).toContainText('Maison');
    await shot(page, 'piece-liste');
    await row.getByRole('button', { name: 'Éteindre les lumières : Salon', exact: true }).click();
    await expect(which(dialog).getByRole('button', { name: 'Salon', exact: true })).toHaveAttribute('aria-pressed', 'true');
    await which(dialog).getByRole('button', { name: 'Toute la maison' }).click();
    await dialog.getByRole('button', { name: 'Enregistrer' }).click();
    await expect(dialog).toBeHidden();
    const whole = page.getByRole('listitem').filter({ hasText: 'Éteindre les lumières : Maison' });
    await choose(whole, 'Modifier Éteindre les lumières : Maison');
    await which(dialog).getByRole('button', { name: 'Salon', exact: true }).click();
    await dialog.getByRole('button', { name: 'Enregistrer' }).click();
    await expect(row).toBeVisible();
    await page.goto('/automations?tab=calendar');
    await page.getByRole('button', { name: 'Jour', exact: true }).click();
    await page.getByRole('button', { name: 'Après' }).click();
    await page.getByRole('button', { name: /23:00, Salon, Éteindre les lumières/ }).click();
    await expect(page.getByRole('region', { name: 'La fois choisie' })).toContainText('Prévue');
    await shot(page, 'piece-calendrier');

    // Dans un scénario : la même question, et le même récit.
    await page.goto(`/automations/new?device=${sensor.deviceId}`);
    const flow = page.getByRole('region', { name: 'Réglage du scénario' });
    const when = page.getByRole('region', { name: 'Quand' });
    await when.getByLabel('Mesure').selectOption('temperature');
    await when.getByLabel(/^Seuil/).fill('90');
    await when.getByRole('button', { name: 'OK' }).click();
    await flow.getByRole('button', { name: /^Alors/ }).click();
    await page.getByRole('region', { name: 'Ajouter une étape' }).getByRole('button', { name: 'Commander un appareil' }).click();
    const then = page.getByRole('region', { name: 'Alors', exact: true });
    await then.getByRole('button', { name: 'Un appareil' }).click();
    await expect(then.getByLabel('Appareil', { exact: true })).toBeVisible();
    await then.getByRole('button', { name: 'Une pièce' }).click();
    await then.getByRole('button', { name: 'Allumer' }).click();
    await then.getByRole('button', { name: 'Salon', exact: true }).click();
    await shot(page, 'piece-etape');
    await then.getByRole('button', { name: 'OK' }).click();
    await expect(flow.getByRole('button', { name: /^Alors/ })).toContainText("2 lumières aujourd'hui");
    await flow.getByLabel('Nom du scénario').fill('Lumière en rentrant');
    await expect(flow.getByRole('status')).toContainText('alors allumer les lumières : Salon.');
    expect(await narrow(page)).toBeLessThanOrEqual(0);
    await shot(page, 'piece-frise');
    await page.getByRole('button', { name: 'Essayer' }).first().click();
    await expect(page.getByText('Allumer les lumières : Salon').last()).toBeVisible();
    await expect(page.getByText(/Lumières qui changeraient|Rien à changer en ce moment|Injoignables en ce moment/)).toBeVisible();
    await shot(page, 'piece-essai');
    await flow.getByRole('button', { name: 'Enregistrer' }).click();
    await expect(page.getByRole('listitem', { name: 'Lumière en rentrant' })).toBeVisible();

    // Supprimer la pièce dit ce qui s'arrêtera ; rien ne s'élargit à toute la maison.
    await page.goto('/rooms');
    await choose(page.getByRole('listitem').filter({ hasText: 'Salon' }), 'Supprimer Salon');
    await expect(dialog).toContainText("2 automatismes vont s'arrêter : « Lumière en rentrant » et Éteindre les lumières : Salon (tous les jours à 23:00)");
    await shot(page, 'piece-supprimer');
    await dialog.getByRole('button', { name: 'Supprimer' }).click();
    await expect(dialog).toBeHidden();
    await page.goto('/automations?tab=schedules');
    const lost = page.getByRole('listitem').filter({ hasText: 'Pièce supprimée' });
    await expect(lost).toContainText('suspendue');
    await expect(lost).toContainText('La pièce qu\'il commandait a été supprimée');
    await shot(page, 'piece-perdue');
  } finally {
    unplug.forEach((stop) => stop());
  }
});

test('une alerte pour toute une pièce, seule ou proposée par Kiwa', async ({ page }) => {
  test.slow();   // la passerelle se branche
  const user = await signUp(page);
  const home = (await user.addPlace('Maison')).id;
  const living = (await user.addRoom('Salon', home)).id;
  await user.addPlace('Atelier');
  const gateway = await user.addDevice('Passerelle', home, living);
  await user.addDevice('Capteur', home);
  const unplug = plugIn(gateway, '../tools/Kiwibi.Simulator/contrat-ampoules.json');
  const dialog = page.getByRole('dialog');
  try {
    await user.putObjects(gateway.deviceId, living);
    await openRule(page);
    await dialog.getByLabel('Lieu surveillé').selectOption('Atelier');
    // Ni pièce ni appareil à l'atelier : il n'y a rien à choisir.
    await expect(dialog.getByRole('button', { name: 'Une pièce' })).toHaveCount(0);
    await dialog.getByLabel('Lieu surveillé').selectOption('Maison');
    await dialog.getByRole('button', { name: 'Une pièce' }).click();
    await dialog.getByRole('button', { name: 'Ajouter', exact: true }).click();
    await expect(dialog.getByRole('alert')).toHaveText('Choisissez une pièce.');
    const rooms = dialog.getByRole('group', { name: 'Pièce surveillée' });
    await rooms.getByRole('button', { name: 'Salon' }).click();
    await expect(rooms.getByRole('button', { name: 'Salon' })).toHaveAttribute('aria-pressed', 'true');
    await shot(page, 'alerte-piece');
    expect(await narrow(page)).toBeLessThanOrEqual(0);
    await dialog.getByRole('button', { name: 'Ajouter', exact: true }).click();
    await expect(dialog).toBeHidden();

    // La liste dit la pièce, et la règle se rouvre telle quelle.
    await page.goto('/alerts');
    const row = page.getByRole('row').filter({ hasText: 'Hors ligne depuis plus de 10 minutes' });
    await expect(row).toContainText('Salon, Maison');
    await shot(page, 'alerte-liste');
    await row.getByRole('button', { name: 'Hors ligne depuis plus de 10 minutes', exact: true }).click();
    await expect(rooms.getByRole('button', { name: 'Salon' })).toHaveAttribute('aria-pressed', 'true');
    await dialog.getByRole('button', { name: 'Annuler' }).click();
    await expect(dialog).toBeHidden();
    // Sur la page d'un appareil de la pièce, elle est là.
    await page.goto(`/devices/${gateway.deviceId}?tab=alerts`);
    await expect(page.getByText('La pièce « Salon, Maison »').filter({ visible: true })).toBeVisible();

    // Kiwa vise la pièce, pour ses lumières comme pour une alerte.
    await addKey(page, 'sk-essai-valide-0123456789wxyz');
    await page.goto('/devices');
    await page.getByRole('button', { name: 'Assistant', exact: true }).click();
    const panel = page.getByRole('region', { name: 'Assistant' });
    await panel.getByRole('button', { name: "J'ai compris" }).click();
    const field = panel.getByLabel('Votre question');
    const lights = panel.getByRole('group', { name: 'Commande à programmer : Éteindre les lumières : Salon' });
    await expect(async () => {
      await field.fill('Éteins le salon à 23 h');
      await field.press('Enter');
      await expect(lights.last()).toBeVisible({ timeout: 8_000 });
    }).toPass({ timeout: 40_000 });
    await expect(lights.last()).toContainText('Ampoule cd12');
    await shot(page, 'kiwa-piece');
    await lights.last().getByRole('button', { name: 'Programmer' }).click();
    await expect(lights.last()).toContainText('Commande programmée.');
    await field.fill('Préviens-moi si un appareil dans le salon ne répond plus');
    await field.press('Enter');
    const rule = panel.getByRole('group', { name: 'Règle proposée : Hors ligne, Salon' });
    await expect(rule).toContainText('Pour la pièce « Salon » : Passerelle.');
    await expect(rule).toContainText('Une règle active surveille déjà la même chose');
    await shot(page, 'kiwa-alerte-piece');

    // Supprimer la pièce dit que l'alerte s'arrêtera aussi.
    await page.goto('/rooms');
    await choose(page.getByRole('listitem').filter({ hasText: 'Salon' }), 'Supprimer Salon');
    await expect(dialog).toContainText("2 automatismes vont s'arrêter");
    await expect(dialog).toContainText('« Hors ligne depuis plus de 10 minutes »');
    await dialog.getByRole('button', { name: 'Supprimer' }).click();
    await expect(dialog).toBeHidden();
    await page.goto('/alerts');
    await expect(row).toContainText('Pièce supprimée');
    await expect(row).toContainText('Suspendue');
  } finally {
    unplug();
  }
});
