import { Page, expect, test } from '@playwright/test';
import { answer, openOrders, plugIn, signUp } from './kiwibi';

const shot = async (page: Page, name: string) => {
  if (!process.env['SHOTS']) return;
  await page.waitForTimeout(400);
  await page.screenshot({ path: `${process.env['SHOTS']}/${name}-${test.info().project.name}.png`, fullPage: true });
};
const narrow = (page: Page) => page.evaluate(() => document.documentElement.scrollWidth - innerWidth);

test('depuis un appareil : une idée déjà remplie, une condition sur une porte, puis tout mettre en pause', async ({ page }) => {
  test.slow();   // les cartes se branchent
  const user = await signUp(page);
  const [home, office] = [(await user.addPlace('Maison', { latitude: 48.85, longitude: 2.35 })).id, (await user.addPlace('Bureau')).id];
  const [doors, sensor, lamp] = [await user.addDevice('Portes', home), await user.addDevice('Capteur', home), await user.addDevice('Lampe', office)];
  const unplug = [plugIn(doors, '../tools/Kiwibi.Simulator/contrat-portes.json'), plugIn(sensor), plugIn(lamp)];
  try {
    // L'éditeur lit une fois ce que portent les cartes : les portes doivent s'être annoncées avant.
    await expect(async () => {
      await page.goto(`/devices/${doors.deviceId}`);
      await openOrders(page);
      await expect(page.getByRole('listitem', { name: 'Salon' }).getByText(/Ouverte|Fermée/)).toBeVisible({ timeout: 2_000 });
    }).toPass({ timeout: 30_000 });
    const dialog = page.getByRole('dialog');
    // La fiche mène aux idées de cet appareil ; elles viennent quand la carte s'est annoncée.
    await expect(async () => {
      await page.goto(`/devices/${sensor.deviceId}`);
      await page.getByRole('button', { name: 'Automatiser' }).click();
      await expect(dialog.getByText('Que faire avec cet appareil ?')).toBeVisible({ timeout: 2_000 });
      await expect(dialog.getByRole('button', { name: 'Risque de gel' })).toBeVisible({ timeout: 2_000 });
    }).toPass({ timeout: 30_000 });
    // Ce qu'il ne sait pas faire n'est pas proposé.
    await expect(dialog.getByRole('button', { name: 'Une fenêtre est restée ouverte' })).toBeHidden();
    await shot(page, 'appareil-idees');
    await dialog.getByRole('button', { name: 'Risque de gel' }).click();
    // Deux appareils mesurent une température : celui d'où l'on vient est choisi.
    await expect(answer(dialog, 'Quel appareil ?')).toHaveText('Capteur (Maison)');
    await dialog.getByRole('button', { name: 'Suivant' }).click();
    await dialog.getByRole('button', { name: 'Activer' }).click();
    await expect(dialog).toBeHidden();
    await expect(page.getByText("C'est actif, dans vos alertes.")).toBeVisible();
    expect(await narrow(page)).toBeLessThanOrEqual(0);

    // « Autre chose… » : le déclencheur est déjà cet appareil.
    await page.getByRole('button', { name: 'Automatiser' }).click();
    await dialog.getByRole('button', { name: 'Autre chose…' }).click();
    const flow = page.getByRole('region', { name: 'Réglage du scénario' });
    const when = page.getByRole('region', { name: 'Quand' });
    await expect(when.getByLabel('Appareil surveillé').locator('option:checked')).toHaveText('Capteur (Maison)');
    await when.getByLabel('Mesure').selectOption('temperature');
    await when.getByLabel(/^Seuil/).fill('-20');
    await when.getByRole('button', { name: 'OK' }).click();
    await flow.getByRole('button', { name: /^Alors/ }).click();
    const add = page.getByRole('region', { name: 'Ajouter une étape' });
    await add.getByRole('button', { name: 'Commander un appareil' }).click();
    const then = page.getByRole('region', { name: 'Alors', exact: true });
    await then.getByLabel('Appareil', { exact: true }).selectOption({ label: 'Lampe (Bureau)' });
    await then.getByLabel('Commande').selectOption('switch');
    await then.getByLabel('État').selectOption({ label: 'Allumer' });
    await then.getByRole('button', { name: 'OK' }).click();

    // Après la première étape, « Seulement si » n'est plus proposé : la frise n'a qu'un chemin.
    await flow.getByRole('button', { name: 'Ajouter une étape ici' }).last().click();
    await expect(add.getByRole('button', { name: 'Commander un appareil' })).toBeVisible();
    await expect(add.getByRole('button', { name: 'Seulement si…' })).toBeHidden();
    await add.getByRole('button', { name: 'Fermer les réglages' }).click();
    await flow.getByRole('button', { name: 'Ajouter une étape ici' }).first().click();
    await add.getByRole('button', { name: 'Seulement si…' }).click();
    const only = page.getByRole('region', { name: 'Seulement si' });
    await only.getByRole('button', { name: 'Un appareil' }).click();
    await expect(flow.getByText('À compléter : l\'étape « Seulement si ».')).toBeVisible();
    await only.getByLabel('Quel appareil ?').selectOption({ label: 'Portes (Maison)' });
    // La valeur du moment aide à choisir.
    await expect(only.getByText(/^En ce moment\s: (Ouverte|Fermée)\.$/)).toBeVisible();
    const now = (await only.getByText(/^En ce moment\s: /).textContent())!.includes('Ouverte') ? 'Ouverte' : 'Fermée';
    await only.getByRole('button', { name: now === 'Ouverte' ? 'Fermée' : 'Ouverte' }).click();
    await shot(page, 'condition-appareil');
    await only.getByRole('button', { name: 'OK' }).click();
    await flow.getByLabel('Nom du scénario').fill('Lampe si la porte le permet');
    // Le panneau met un instant à se fermer, et il a lui aussi un texte annoncé.
    await expect(only).toBeHidden();
    await expect(flow.getByRole('status')).toContainText(/seulement si .*\s: (Ouverte|Fermée), alors Lampe/);
    expect(await narrow(page)).toBeLessThanOrEqual(0);
    await shot(page, 'condition-frise');
    await flow.getByRole('button', { name: 'Enregistrer' }).click();

    // La température est vraie, la porte non : il ne part pas. Il se retrouve depuis la porte.
    const row = page.getByRole('listitem', { name: 'Lampe si la porte le permet' });
    await expect(row).toContainText('Jamais parti');
    await page.goto(`/devices/${doors.deviceId}?tab=automations`);
    await expect(row).toBeVisible();

    // Tout mettre en pause : un appui, et toujours une fin.
    await page.goto('/automations');
    await expect(row).toBeVisible();
    await page.getByRole('button', { name: 'Tout mettre en pause' }).click();
    await expect(dialog.getByLabel('Où ?').locator('option')).toHaveText(['Tous mes lieux', 'Bureau', 'Maison']);
    await dialog.getByRole('button', { name: "Jusqu'à une date…" }).click();
    await expect(dialog.getByRole('button', { name: 'Mettre en pause', exact: true })).toBeEnabled();
    await shot(page, 'pause-choisir');
    await dialog.getByLabel('Où ?').selectOption({ label: 'Maison' });
    await dialog.getByRole('button', { name: "Jusqu'au matin" }).click();
    await expect(dialog).toBeHidden();
    const band = page.getByRole('region', { name: 'Automatismes en pause' });
    await expect(band).toContainText(/En pause jusqu'à .*07:00.*Pour Maison\. Demandé par Dominique Durand\. Les alertes continuent\./);
    await expect(row).toContainText("En pause pour l'instant");
    expect(await narrow(page)).toBeLessThanOrEqual(0);
    await shot(page, 'pause-bandeau');

    // La fiche d'un appareil montre ses scénarios, même s'il ne fait que les retenir, et la pause de son lieu.
    await page.goto(`/devices/${doors.deviceId}?tab=automations`);
    await expect(row).toContainText("En pause pour l'instant");
    await expect(band).toBeVisible();
    expect(await narrow(page)).toBeLessThanOrEqual(0);
    await shot(page, 'appareil-scenarios');

    // Le tableau de bord le rappelle, et permet de reprendre.
    await page.goto('/dashboard');
    await expect(band).toBeVisible();
    await shot(page, 'pause-tableau');
    await band.getByRole('button', { name: 'Reprendre maintenant' }).click();
    await expect(page.getByText('Les automatismes ont repris.')).toBeVisible();
    await expect(band).toBeHidden();
  } finally {
    unplug.forEach((stop) => stop());
  }
});
