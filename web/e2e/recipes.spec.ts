import { Page, expect, test } from '@playwright/test';
import { addKey, answer, openIdea, plugIn, signUp } from './kiwibi';

const shot = async (page: Page, name: string) => {
  if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/${name}-${test.info().project.name}.png`, fullPage: true });
};

test('le congélateur se réchauffe : une réponse, et la règle est active', async ({ page }) => {
  test.slow();   // la carte se branche
  const user = await signUp(page);
  const place = (await user.addPlace('Cuisine')).id;
  const probe = await user.addDevice('Sonde du congélateur', place);
  const dialog = page.getByRole('dialog');
  await page.goto('/alerts');
  await page.getByRole('button', { name: 'Trouver une idée' }).click();
  await expect(dialog.getByRole('button', { name: 'Un appareil ne répond plus' })).toBeVisible();
  await dialog.getByText("Avec d'autres appareils").click();
  await expect(dialog.getByRole('listitem').filter({ hasText: 'Le congélateur se réchauffe' })).toContainText('Il faut une sonde de température.');

  const unplug = plugIn(probe);
  try {
    await openIdea(page, 'Le congélateur se réchauffe', '/alerts');
    // Son nom le dit : elle est déjà choisie.
    await expect(answer(dialog, 'Quel appareil ?')).toHaveText('Sonde du congélateur (Cuisine)');
    await expect(page.getByLabel('Me prévenir au-dessus de (°C)')).toHaveValue('-15');
    await expect(page.getByText(/Ces 7 derniers jours\s: .*°C/)).toBeVisible();
    await shot(page, 'recette-reglages');
    await dialog.getByRole('button', { name: 'Suivant' }).click();
    await expect(dialog.getByRole('heading', { name: 'Le congélateur se réchauffe' })).toBeFocused();
    await expect(dialog.getByText('Vous le retrouverez dans : Alertes.')).toBeVisible();
    await expect(page.getByText('Sonde du congélateur (Cuisine) : Température au-dessus de -15 °C pendant plus de 10 minutes')).toBeVisible();
    await shot(page, 'recette-congelateur');
    await page.getByRole('button', { name: 'Activer' }).click();
    // La page n'a pas bougé : la règle y est, en couleur.
    await expect(dialog).toBeHidden();
    const rule = page.getByRole('row').filter({ hasText: 'Le congélateur se réchauffe' });
    await expect(rule).toContainText('Active');
    await expect(rule).toHaveClass(/kb-fresh/);
    await shot(page, 'recette-rangee');

    // Une seconde fois : pas de doublon.
    await openIdea(page, 'Le congélateur se réchauffe', '/alerts');
    await expect(page.getByText('« Le congélateur se réchauffe » le fait déjà.')).toBeVisible();
    await expect(page.getByRole('button', { name: 'Suivant' })).toBeDisabled();
    await page.getByLabel('Me prévenir au-dessus de (°C)').fill('-10');
    await expect(page.getByRole('button', { name: 'Suivant' })).toBeEnabled();
    // L'autre façon : sa vitesse, plutôt qu'une valeur.
    await page.getByRole('button', { name: 'Ça se réchauffe vite' }).click();
    await expect(page.getByLabel('De combien (°C)')).toHaveValue('3');
    await dialog.getByRole('button', { name: 'Suivant' }).click();
    await expect(page.getByText('Sonde du congélateur (Cuisine) : Température qui monte de 3 °C en 1 heure')).toBeVisible();
    await shot(page, 'recette-vite');
  } finally {
    unplug();
  }
});

test('allumer quand la porte s’ouvre la nuit, puis tout éteindre le soir', async ({ page }) => {
  test.slow();   // les cartes se branchent
  const user = await signUp(page);
  const place = (await user.addPlace('Maison', { latitude: 48.85, longitude: 2.35 })).id;
  const [doors, home] = [await user.addDevice('Portes', place), await user.addDevice('Passerelle', place)];
  const unplug = [plugIn(doors, '../tools/Kiwibi.Simulator/contrat-portes.json'), plugIn(home, '../tools/Kiwibi.Simulator/contrat-ampoules.json')];
  try {
    const dialog = await openIdea(page, "Allumer quand la porte s'ouvre, la nuit");
    await expect(page.getByRole('button', { name: 'Suivant' })).toBeDisabled();
    await dialog.getByRole('group', { name: 'Quelle porte ou fenêtre ?' }).getByRole('button').first().click();
    await dialog.getByRole('group', { name: 'Quelle lampe ou prise ?' }).getByRole('button').first().click();
    await expect(page.getByText(/La prochaine nuit\s: de/)).toBeVisible();
    // Revenir à la liste et reprendre une autre idée ne garde rien de la première.
    await dialog.getByRole('button', { name: 'Retour' }).click();
    await dialog.getByRole('button', { name: 'Une fenêtre est restée ouverte' }).click();
    await expect(dialog.getByRole('group', { name: 'Quelle porte ou fenêtre ?' }).getByRole('button').first()).toBeVisible();
    await expect(answer(dialog, 'Quelle porte ou fenêtre ?')).toHaveCount(0);
    await dialog.getByRole('button', { name: 'Retour' }).click();
    await dialog.getByRole('button', { name: "Allumer quand la porte s'ouvre, la nuit" }).click();
    await dialog.getByRole('group', { name: 'Quelle porte ou fenêtre ?' }).getByRole('button').first().click();
    await dialog.getByRole('group', { name: 'Quelle lampe ou prise ?' }).getByRole('button').first().click();
    await dialog.getByRole('button', { name: 'Suivant' }).click();
    await expect(page.getByText(/quand il fait nuit.*alors/)).toBeVisible();
    // Un retour garde les réponses.
    await dialog.getByRole('button', { name: 'Retour' }).click();
    await expect(answer(dialog, 'Quelle porte ou fenêtre ?')).toHaveCount(1);
    await dialog.getByRole('button', { name: 'Suivant' }).click();
    await shot(page, 'recette-porte');
    await page.getByRole('button', { name: 'Activer' }).click();
    await expect(page.getByText("C'est actif.")).toBeVisible();
    const made = page.getByRole('tabpanel', { name: 'Scénarios' }).getByRole('listitem', { name: "Allumer quand la porte s'ouvre, la nuit" });
    await expect(made).toBeVisible();
    await expect(made).not.toContainText('Suspendu');

    await openIdea(page, 'Tout éteindre le soir');
    await dialog.getByRole('button', { name: 'Suivant' }).click();
    await expect(page.getByText(/Éteindre les lumières\s: Maison\. Tous les jours à 23:00/)).toBeVisible();
    await shot(page, 'recette-soir');
    await page.getByRole('button', { name: 'Activer' }).click();
    // Rangé dans un autre onglet : il s'ouvre.
    const evening = page.getByRole('tabpanel', { name: 'Commandes programmées' }).getByRole('listitem').filter({ hasText: 'Éteindre les lumières : Maison' });
    await expect(evening).toHaveClass(/kb-fresh/);
    await shot(page, 'creer-recettes');
    await openIdea(page, 'Tout éteindre le soir');
    await expect(page.getByText('Cette commande est déjà programmée à ce moment-là.')).toBeVisible();

    // Depuis une autre page : elle reste, et un message mène à ce qui vient d'être créé.
    await openIdea(page, 'Allumer au coucher du soleil', '/alerts');
    await dialog.getByRole('group', { name: 'Quelle lampe ou prise ?' }).getByRole('button').first().click();
    await page.getByLabel('Décalage').selectOption({ label: '15 minutes avant' });
    await expect(page.getByText(/Prochaines fois\s:/)).toBeVisible();
    await shot(page, 'recette-soleil');
    await dialog.getByRole('button', { name: 'Suivant' }).click();
    await page.getByRole('button', { name: 'Activer' }).click();
    await expect(dialog).toBeHidden();
    await expect(page).toHaveURL(/\/alerts$/);
    await page.getByRole('status').filter({ hasText: "C'est actif, dans vos automatismes." }).getByRole('button', { name: 'Voir' }).click();
    await expect(page.getByRole('listitem').filter({ hasText: '15 minutes avant le coucher du soleil' })).toBeVisible();
  } finally {
    unplug.forEach((stop) => stop());
  }
});

test('dire ce que l’on veut : Kiwa prépare un message pour la nuit, puis une commande au coucher du soleil', async ({ page }) => {
  test.slow();   // la carte se branche
  const user = await signUp(page);
  const place = (await user.addPlace('Maison', { latitude: 48.85, longitude: 2.35 })).id;
  const lamp = await user.addDevice('Lampe', place);
  const unplug = plugIn(lamp);
  try {
    // Sans clé d'IA, la fenêtre n'en parle pas.
    const find = async () => {
      await page.goto('/automations');
      await page.getByRole('button', { name: 'Trouver une idée' }).click();
    };
    await find();
    await expect(page.getByText("Prêt à l'emploi, avec vos appareils")).toBeVisible();
    await expect(page.getByLabel('Dites ce que vous voulez')).toHaveCount(0);
    await addKey(page, 'sk-essai-valide-0123456789wxyz');
    await page.goto('/devices/' + lamp.deviceId);
    await expect(page.getByText('En ligne').first()).toBeVisible({ timeout: 15_000 });

    await find();
    const wish = page.getByLabel('Dites ce que vous voulez');
    await wish.fill('Préviens-moi la nuit si la lampe ne répond plus');
    await shot(page, 'creer-kiwa');
    await wish.press('Enter');
    // Rien ne part avant l'accord ; ensuite, la phrase n'est pas à retaper.
    const panel = page.getByRole('region', { name: 'Assistant' });
    await panel.getByRole('button', { name: "J'ai compris" }).click();
    const card = panel.getByRole('group', { name: 'Scénario proposé : Hors ligne, Lampe' });
    await expect(card).toContainText('me prévenir', { timeout: 15_000 });
    await expect(card).toContainText('{appareil} ne répond plus depuis {heure}');
    await expect(card).toContainText('quand il fait nuit');
    expect(await page.evaluate(() => document.documentElement.scrollWidth - innerWidth)).toBeLessThanOrEqual(0);
    await shot(page, 'kiwa-message');
    await card.getByRole('button', { name: 'Créer le scénario' }).click();
    await expect(card.getByText('Scénario créé.')).toBeVisible();

    await find();
    await wish.fill('Allume la lampe une demi-heure avant le coucher du soleil');
    await page.getByRole('button', { name: 'Demander à Kiwa' }).click();
    const command = panel.getByRole('group', { name: /Commande à programmer/ });
    await expect(command).toContainText('Tous les jours, 30 minutes avant le coucher du soleil', { timeout: 15_000 });
    await shot(page, 'kiwa-soleil');
    await command.getByRole('button', { name: 'Programmer' }).click();
    await expect(command.getByText('Commande programmée.')).toBeVisible();
  } finally {
    unplug();
  }
});
