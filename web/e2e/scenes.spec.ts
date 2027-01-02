import { Page, expect, test } from '@playwright/test';
import { addKey, choose, plugIn, setTime, signUp } from './kiwibi';

const shot = async (page: Page, name: string) => {
  if (!process.env['SHOTS']) return;
  await page.waitForTimeout(500);
  await page.screenshot({ path: `${process.env['SHOTS']}/${name}-${test.info().project.name}.png` });
};

test('une ambiance part toute seule, à une heure ou dans un scénario', async ({ page }) => {
  test.slow();   // les cartes se branchent
  const user = await signUp(page);
  const home = (await user.addPlace('Maison')).id;
  const [gateway, sensor] = [await user.addDevice('Passerelle', home), await user.addDevice('Capteur', home)];
  const unplug = [plugIn(gateway, '../tools/Kiwibi.Simulator/contrat-ampoules.json'), plugIn(sensor)];
  const dialog = page.getByRole('dialog');
  try {
    await page.goto('/dashboard');
    await expect(page.getByRole('switch', { name: 'Salon : marche ou arrêt' })).toBeChecked({ timeout: 30_000 });
    // Créée à l'écran : on y prend la lampe telle qu'elle est.
    await page.getByRole('button', { name: /Créer une ambiance/ }).click();
    await dialog.getByRole('checkbox', { name: /^Salon/ }).check();
    await dialog.getByRole('button', { name: 'Continuer' }).click();
    await dialog.getByRole('button', { name: 'Enregistrer', exact: true }).click();
    await expect(dialog).toBeHidden();

    // À une heure.
    await page.goto('/automations?tab=schedules');
    await page.getByRole('button', { name: 'Programmer une commande' }).click();
    await dialog.getByRole('button', { name: 'Une ambiance' }).click();
    await dialog.getByRole('button', { name: 'Programmer', exact: true }).click();
    await expect(dialog.getByRole('alert')).toContainText('Choisissez une ambiance.');
    await dialog.getByRole('group', { name: 'Quelle ambiance ?' }).getByRole('button', { name: 'Soirée film' }).click();
    await setTime(dialog.getByRole('group', { name: 'Heure' }), '21:00');
    await shot(page, 'ambiance-programmer');
    await dialog.getByRole('button', { name: 'Programmer', exact: true }).click();
    await expect(dialog).toBeHidden();
    const row = page.getByRole('listitem').filter({ hasText: "Lancer l'ambiance : Soirée film" });
    await expect(row).toContainText('Maison');
    await choose(row, "Modifier Lancer l'ambiance : Soirée film");
    await expect(dialog.getByRole('button', { name: 'Soirée film' })).toHaveAttribute('aria-pressed', 'true');
    await dialog.getByRole('button', { name: 'Enregistrer' }).click();
    await expect(dialog).toBeHidden();
    await page.goto('/automations?tab=calendar');
    await page.getByRole('button', { name: 'Jour', exact: true }).click();
    await page.getByRole('button', { name: 'Après' }).click();
    await page.getByRole('button', { name: /21:00, Soirée film, Lancer une ambiance/ }).click();
    await expect(page.getByRole('region', { name: 'La fois choisie' })).toContainText('Prévue');
    await shot(page, 'ambiance-calendrier');

    // Dans un scénario, puis à l'essai.
    await page.goto(`/automations/new?device=${sensor.deviceId}`);
    const flow = page.getByRole('region', { name: 'Réglage du scénario' });
    const when = page.getByRole('region', { name: 'Quand' });
    await when.getByLabel('Mesure').selectOption('temperature');
    await when.getByLabel(/^Seuil/).fill('90');
    await when.getByRole('button', { name: 'OK' }).click();
    await flow.getByRole('button', { name: /^Alors/ }).click();
    await shot(page, 'ambiance-ajouter');
    await page.getByRole('region', { name: 'Ajouter une étape' }).getByRole('button', { name: 'Lancer une ambiance' }).click();
    const then = page.getByRole('region', { name: 'Alors', exact: true });
    await then.getByRole('button', { name: 'Soirée film' }).click();
    await shot(page, 'ambiance-etape');
    await then.getByRole('button', { name: 'OK' }).click();
    await flow.getByLabel('Nom du scénario').fill('Le soir');
    await expect(flow.getByRole('status')).toContainText("alors lancer l'ambiance : Soirée film.");
    await shot(page, 'ambiance-frise');
    await page.getByRole('button', { name: 'Essayer' }).first().click();
    await expect(page.getByText("Lancer l'ambiance : Soirée film").last()).toBeVisible();
    await expect(page.getByText(/Ce qui changerait|Rien à changer en ce moment/)).toBeVisible();
    await flow.getByRole('button', { name: 'Enregistrer' }).click();
    await expect(page.getByRole('listitem', { name: 'Le soir' })).toBeVisible();

    // La supprimer dit ce qui s'arrêtera.
    await page.goto('/automations?tab=scenes');
    await page.getByRole('button', { name: 'Autres actions pour Soirée film' }).click();
    await page.getByRole('button', { name: 'Mettre Soirée film à la corbeille' }).click();
    await expect(dialog).toContainText("2 automatismes la lancent et s'arrêteront : « Le soir » et Lancer l'ambiance : Soirée film (tous les jours à 21:00).");
    await shot(page, 'ambiance-supprimer');
  } finally {
    unplug.forEach((stop) => stop());
  }
});

test('une ambiance se crée des réglages du moment, se lance, et se remet comme avant', async ({ page }) => {
  test.slow();
  const account = await signUp(page);
  const place = await account.addPlace('Maison');
  const gateway = await account.addDevice('Passerelle', place.id);
  const unplug = plugIn(gateway, '../tools/Kiwibi.Simulator/contrat-ampoules.json');
  try {
    await page.goto('/dashboard');
    const lamp = page.getByRole('switch', { name: 'Salon : marche ou arrêt' });
    await expect(lamp).toBeChecked({ timeout: 30_000 });

    // Quels appareils : l'ampoule telle qu'elle est.
    await expect(page.getByRole('listitem', { name: 'Créer une ambiance' })).toContainText("Plusieurs lampes et appareils réglés d'un seul geste.");
    await shot(page, 'ambiances-vide');
    await page.getByRole('button', { name: /Créer une ambiance/ }).click();
    const dialog = page.getByRole('dialog');
    await expect(dialog.getByRole('button', { name: 'Continuer' })).toBeDisabled();
    const line = dialog.getByRole('checkbox', { name: /^Salon/ });
    await expect(dialog.getByRole('listitem').filter({ hasText: 'Salon' })).toContainText('blanc chaud');
    await line.check();
    await shot(page, 'ambiances-choisir');
    await dialog.getByRole('button', { name: 'Continuer' }).click();

    // Un nom proposé, qui suit l'icône tant qu'on n'en tape pas un ; un réglage changé.
    await expect(dialog.getByLabel('Nom')).toHaveValue('Soirée film');
    await dialog.getByRole('button', { name: 'Bonne nuit' }).click();
    await expect(dialog.getByLabel('Nom')).toHaveValue('Bonne nuit');
    await dialog.getByLabel('Nom').fill('Au lit');
    await dialog.getByRole('button', { name: 'Fête' }).click();
    await expect(dialog.getByLabel('Nom')).toHaveValue('Au lit');
    await dialog.getByRole('button', { name: 'Changer Salon' }).click();
    await dialog.getByLabel('Luminosité').fill('20');
    await expect(dialog.getByRole('listitem').filter({ hasText: 'Salon' })).toContainText('20 %');
    await shot(page, 'ambiances-regler');
    await dialog.getByLabel('Allumée').uncheck();
    await expect(dialog.getByLabel('Luminosité')).toHaveCount(0);
    await dialog.getByRole('button', { name: 'Enregistrer et lancer' }).click();

    // Chaque appareil dit ce qu'il a fait ; l'accueil suit.
    await expect(dialog.getByRole('heading', { name: 'Au lit' })).toBeVisible();
    await expect(dialog.getByRole('img', { name: 'Fait' })).toBeVisible({ timeout: 20_000 });
    await shot(page, 'ambiances-resultat');
    await dialog.getByRole('button', { name: 'Fermer' }).last().click();
    await expect(dialog).toBeHidden();
    await expect(lamp).not.toBeChecked({ timeout: 15_000 });

    // Remise comme avant depuis la tuile, puis plus rien à remettre.
    const back = page.getByRole('listitem', { name: 'Au lit' }).getByRole('button', { name: '« Au lit » : remettre comme avant' });
    await expect(back).toBeVisible();
    await shot(page, 'ambiances-tuile');
    await back.click();
    await expect(dialog.getByRole('img', { name: 'Fait' })).toBeVisible({ timeout: 20_000 });
    await dialog.getByRole('button', { name: 'Fermer' }).last().click();
    await expect(dialog).toBeHidden();
    await expect(lamp).toBeChecked({ timeout: 15_000 });
    await expect(back).toHaveCount(0);

    // Modifiée, elle garde ce qui avait été choisi ; supprimée, « Annuler » la rend.
    await page.goto('/automations?tab=scenes');
    const scenes = page.getByRole('region', { name: 'Ambiances' });
    const more = scenes.getByRole('button', { name: 'Autres actions pour Au lit' });
    await more.click();
    await page.getByRole('button', { name: 'Modifier Au lit' }).click();
    await expect(dialog.getByRole('listitem').filter({ hasText: 'Salon' })).toContainText('Éteinte');
    await dialog.getByRole('button', { name: 'Continuer' }).click();
    await dialog.getByLabel('Nom').fill('Dodo');
    await dialog.getByRole('button', { name: 'Enregistrer', exact: true }).click();
    await expect(dialog).toBeHidden();
    await expect(scenes.getByRole('button', { name: 'Lancer « Dodo »' })).toBeVisible();
    await scenes.getByRole('button', { name: 'Autres actions pour Dodo' }).click();
    await page.getByRole('button', { name: 'Mettre Dodo à la corbeille' }).click();
    await dialog.getByRole('button', { name: 'Mettre à la corbeille' }).click();
    await expect(scenes.getByRole('button', { name: 'Lancer « Dodo »' })).toHaveCount(0);
    // La fenêtre qui se ferme a aussi son bouton « Annuler ».
    await expect(dialog).toBeHidden();
    await page.getByRole('button', { name: 'Annuler' }).click();
    await expect(scenes.getByRole('button', { name: 'Lancer « Dodo »' })).toBeVisible();
  } finally {
    unplug();
  }
});

test("Kiwa prépare une ambiance : rien ne part avant l'accord", async ({ page }) => {
  test.slow();   // la carte se branche
  const user = await signUp(page);
  const home = (await user.addPlace('Maison')).id;
  const gateway = await user.addDevice('Passerelle', home);
  const unplug = plugIn(gateway, '../tools/Kiwibi.Simulator/contrat-ampoules.json');
  const dialog = page.getByRole('dialog');
  try {
    await page.goto('/dashboard');
    const lamp = page.getByRole('switch', { name: 'Salon : marche ou arrêt' });
    await expect(lamp).toBeChecked({ timeout: 30_000 });
    // Prise telle qu'elle est, la lampe est ensuite éteinte : l'ambiance la rallumera.
    await page.getByRole('button', { name: /Créer une ambiance/ }).click();
    await dialog.getByRole('checkbox', { name: /^Salon/ }).check();
    await dialog.getByRole('button', { name: 'Continuer' }).click();
    await dialog.getByRole('button', { name: 'Enregistrer', exact: true }).click();
    await expect(dialog).toBeHidden();
    await lamp.click();
    await expect(lamp).not.toBeChecked({ timeout: 15_000 });

    await addKey(page, 'sk-essai-valide-0123456789wxyz');
    await page.goto('/devices');
    await page.getByRole('button', { name: 'Assistant', exact: true }).click();
    const panel = page.getByRole('region', { name: 'Assistant' });
    await panel.getByRole('button', { name: "J'ai compris" }).click();
    const field = panel.getByLabel('Votre question');
    const now = panel.getByRole('group', { name: 'Ambiance à lancer : Soirée film' });
    await expect(async () => {
      await field.fill("Lance l'ambiance du film");
      await field.press('Enter');
      await expect(now.last()).toContainText('Ce qui changerait : Salon', { timeout: 8_000 });
    }).toPass({ timeout: 40_000 });
    await shot(page, 'kiwa-ambiance');
    await now.last().getByRole('button', { name: "Lancer l'ambiance" }).click();
    // Le même compte rendu que depuis l'accueil, ampoule par ampoule.
    await expect(dialog.getByRole('img', { name: 'Fait' })).toBeVisible({ timeout: 20_000 });
    await expect(dialog.getByRole('button', { name: 'Remettre comme avant' })).toBeVisible();
    await shot(page, 'kiwa-ambiance-lancee');
    await dialog.getByRole('button', { name: 'Fermer' }).last().click();
    await expect(dialog).toBeHidden();
    await expect(now.last()).toContainText('Ambiance lancée.');

    await field.fill("Lance l'ambiance du film tous les soirs à 21 h");
    await field.press('Enter');
    const later = panel.getByRole('group', { name: 'Ambiance à programmer : Soirée film' });
    await expect(later).toContainText('Prochaines fois :');
    await shot(page, 'kiwa-ambiance-programmer');
    await later.getByRole('button', { name: 'Programmer' }).click();
    await expect(later).toContainText('Ambiance programmée.');
    await page.goto('/automations?tab=schedules');
    await expect(page.getByRole('listitem').filter({ hasText: "Lancer l'ambiance : Soirée film" })).toBeVisible();
  } finally {
    unplug();
  }
});
