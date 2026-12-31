import { expect, test } from '@playwright/test';
import { addKey, choose, openRuleWithMeasures, plugIn, signUp } from './kiwibi';

test("poser une question à l'assistant, vérifier sa réponse et retrouver la conversation", async ({ page }, info) => {
  const user = await signUp(page);
  const place = await user.addPlace('Serre');
  const device = await user.addDevice('Sonde', place.id);
  await page.goto('/devices');
  const button = page.getByRole('button', { name: 'Assistant', exact: true });
  await expect(page.getByRole('button', { name: 'Mon profil' })).toBeVisible();
  await expect(button).toBeHidden();   // pas de clé, pas d'assistant

  const unplug = plugIn(device);
  try {
    const account = await addKey(page, 'sk-essai-valide-0123456789wxyz');
    await expect(button).toBeVisible();
    await page.goto('/devices/' + device.deviceId);
    await expect(page.getByText('En ligne').first()).toBeVisible({ timeout: 15_000 });
    await expect(page.getByText('Température').first()).toBeVisible({ timeout: 15_000 });

    await button.click();
    const panel = page.getByRole('region', { name: 'Assistant' });
    // Rien ne part avant d'avoir dit ce qui part.
    await expect(panel.getByText('Il n\'envoie jamais vos photos')).toBeVisible();
    await expect(panel.getByLabel('Votre question')).toBeHidden();
    await panel.getByRole('button', { name: "J'ai compris" }).click();

    const field = panel.getByLabel('Votre question');
    await field.fill('Quel est le maximum ?');
    await field.press('Enter');
    await expect(panel.getByText(/Le maximum est de [\d,]+ °C\./)).toBeVisible({ timeout: 15_000 });
    await expect(field).toHaveValue('');
    expect(await page.evaluate(() => document.documentElement.scrollWidth - innerWidth)).toBeLessThanOrEqual(0);
    if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/assistant-${info.project.name}.png` });

    // La preuve mène à la courbe lue. Sur téléphone, le volet s'efface pour la laisser voir.
    await panel.getByRole('link', { name: 'Température, Sonde' }).click();
    await expect(page).toHaveURL(/tab=measures&metric=temperature&hours=24/);
    await expect(page.getByRole('tab', { name: 'Mesures' })).toHaveAttribute('aria-selected', 'true');
    if (info.project.name === 'mobile') {
      await expect(panel).toBeHidden();
      await button.click();
    }
    await expect(panel.getByText('Quel est le maximum ?')).toBeVisible();

    // Après un nouveau chargement, la conversation se retrouve, et s'efface.
    await page.reload();
    await button.click();
    await panel.getByRole('button', { name: 'Vos conversations' }).click();
    const list = page.getByRole('region', { name: 'Conversations' });
    await list.getByRole('button', { name: /^Quel est le maximum/ }).click();
    await expect(panel.getByText(/Le maximum est de/)).toBeVisible();
    await panel.getByRole('button', { name: 'Vos conversations' }).click();
    if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/conversations-${info.project.name}.png` });
    await list.getByRole('button', { name: /^Supprimer/ }).click();
    await page.getByRole('dialog').getByRole('button', { name: 'Supprimer' }).click();
    await expect(page.getByRole('dialog')).toBeHidden();
    await expect(list.getByText("Aucune conversation pour l'instant.")).toBeVisible();

    await page.goto('/account?tab=apps');
    await expect(account.getByText('3 appels sur 2 000 au plus')).toBeVisible();
  } finally {
    unplug();
  }
});

test("une clé que le service n'accepte plus ferme l'assistant et se signale", async ({ page }) => {
  await signUp(page);
  const card = await addKey(page, 'sk-essai-perdue-0123456789wxyz');
  const button = page.getByRole('button', { name: 'Assistant', exact: true });
  await button.click();
  const panel = page.getByRole('region', { name: 'Assistant' });
  await panel.getByRole('button', { name: "J'ai compris" }).click();
  await panel.getByRole('button', { name: 'Quels appareils sont hors ligne ?' }).click();
  await expect(panel.getByRole('alert')).toContainText('refuse la clé');
  await expect(button).toBeHidden();

  await page.reload();
  await expect(card.getByText('Clé refusée')).toBeVisible();
});

test("une règle proposée par l'assistant n'existe qu'après accord, et se modifie avant", async ({ page }, info) => {
  const user = await signUp(page);
  const place = await user.addPlace('Serre');
  const probe = await user.addDevice('Sonde', place.id);
  const other = await user.addDevice('Thermostat', place.id);
  const unplug = [plugIn(probe), plugIn(other)];
  try {
    await page.goto('/devices');
    await addKey(page, 'sk-essai-valide-0123456789wxyz');
    // Les deux ont envoyé une température : la règle du lieu les concerne.
    for (const device of [probe, other]) {
      await page.goto('/devices/' + device.deviceId);
      await expect(page.getByText('Température').first()).toBeVisible({ timeout: 15_000 });
    }
    await page.goto('/alerts');
    const button = page.getByRole('button', { name: 'Assistant', exact: true });
    await button.click();
    const panel = page.getByRole('region', { name: 'Assistant' });
    await panel.getByRole('button', { name: "J'ai compris" }).click();
    const field = panel.getByLabel('Votre question');
    const ask = async () => {
      await field.fill('Préviens-moi au-dessus de -50 °C');
      await field.press('Enter');
    };
    await ask();

    const card = panel.getByRole('group', { name: 'Règle proposée : Température, Serre' });
    await expect(card.getByText('Pour tout le lieu « Serre » : Sonde, Thermostat.')).toBeVisible({ timeout: 15_000 });
    await expect(card.getByText(/Déjà le cas maintenant/)).toBeVisible();
    expect(await page.evaluate(() => document.documentElement.scrollWidth - innerWidth)).toBeLessThanOrEqual(0);
    if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/fiche-${info.project.name}.png` });

    // Modifiée : un seul appareil, un autre seuil.
    await card.getByRole('button', { name: 'Modifier' }).click();
    const dialog = page.getByRole('dialog');
    await expect(dialog.getByLabel('Seuil (°C)')).toHaveValue('-50');
    await dialog.getByRole('button', { name: 'Un appareil', exact: true }).click();
    await dialog.getByLabel('Appareil surveillé').selectOption('Sonde');
    await dialog.getByLabel('Seuil (°C)').fill('45');
    await expect(dialog.getByText('La règle vaut pour tous les appareils du lieu.')).toBeHidden();
    if (process.env['SHOTS']) await page.waitForTimeout(500);   // la fenêtre finit d'apparaître
    if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/fiche-modifier-${info.project.name}.png` });
    await dialog.getByRole('button', { name: 'Créer la règle' }).click();
    await expect(dialog).toBeHidden();
    await expect(card.getByText('Règle créée.')).toBeVisible();
    await expect(card.getByText('Température au-dessus de 45 °C')).toBeVisible();

    // Une seconde, écartée : elle ne laisse rien.
    await ask();
    const second = panel.getByRole('group', { name: 'Règle proposée : Température, Serre' }).nth(1);
    await second.getByRole('button', { name: 'Ignorer' }).click({ timeout: 15_000 });
    await expect(second.getByText('Proposition écartée.')).toBeVisible();

    // La page des alertes, ouverte derrière, montre la règle créée et elle seule.
    await panel.getByRole('button', { name: 'Fermer' }).click();
    await expect(page.getByRole('button', { name: 'Température, Serre', exact: true })).toHaveCount(1);
    await expect(page.getByText('Température au-dessus de 45 °C').first()).toBeVisible();
  } finally {
    unplug.forEach((stop) => stop());
  }
});

test("un appareil fermé à l'assistant le reste", async ({ page }) => {
  const user = await signUp(page);
  const place = await user.addPlace('Chambre');
  const device = await user.addDevice('Berceau', place.id);
  await page.goto('/devices/' + device.deviceId);
  const open = async () => {
    await choose(page.getByRole('region', { name: 'Appareil' }).first(), 'Modifier');
    return page.getByRole('dialog');
  };
  let dialog = await open();
  await dialog.getByLabel("Utilisable par l'assistant").uncheck();
  await dialog.getByRole('button', { name: 'Enregistrer' }).click();
  await expect(dialog).toBeHidden();
  await page.reload();
  dialog = await open();
  await expect(dialog.getByLabel("Utilisable par l'assistant")).not.toBeChecked();
});

test("une commande proposée par l'assistant ne part qu'après accord, et montre son résultat", async ({ page }, info) => {
  test.slow();   // la carte se branche, se débranche, puis revient
  const user = await signUp(page);
  const place = await user.addPlace('Atelier');
  const lamp = await user.addDevice('Lampe', place.id);
  let unplug = plugIn(lamp);
  try {
    await page.goto('/devices');
    await addKey(page, 'sk-essai-valide-0123456789wxyz');
    await page.goto('/devices/' + lamp.deviceId);
    await expect(page.getByText('En ligne').first()).toBeVisible({ timeout: 15_000 });
    await page.getByRole('button', { name: 'Assistant', exact: true }).click();
    const panel = page.getByRole('region', { name: 'Assistant' });
    await panel.getByRole('button', { name: "J'ai compris" }).click();
    const field = panel.getByLabel('Votre question');
    const ask = async () => {
      await field.fill('Allume la lampe');
      await field.press('Enter');
    };
    await ask();

    const cards = panel.getByRole('group', { name: /^Commande proposée/ });
    const card = cards.first();
    await expect(card.getByText(/Éteindre.*devient.*Allumer/)).toBeVisible({ timeout: 15_000 });
    expect(await page.evaluate(() => document.documentElement.scrollWidth - innerWidth)).toBeLessThanOrEqual(0);
    if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/commande-${info.project.name}.png` });
    await card.getByRole('button', { name: 'Envoyer' }).click();
    await expect(card.getByText("C'est fait, l'appareil l'a confirmé.")).toBeVisible({ timeout: 15_000 });
    if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/commande-faite-${info.project.name}.png` });
    await expect(card.getByRole('button')).toHaveCount(0);

    // Hors ligne, le bouton attend ; il revient avec la carte, sans rien recharger.
    await ask();
    const second = cards.nth(1);
    await expect(second.getByRole('button', { name: 'Envoyer' })).toBeEnabled({ timeout: 15_000 });
    unplug();
    await expect(second.getByText(/est hors ligne/)).toBeVisible({ timeout: 15_000 });
    await expect(second.getByRole('button', { name: 'Envoyer' })).toBeDisabled();
    unplug = plugIn(lamp);
    await expect(second.getByRole('button', { name: 'Envoyer' })).toBeEnabled({ timeout: 15_000 });
    await second.getByRole('button', { name: 'Ignorer' }).click();
    await expect(second.getByText('Proposition écartée.')).toBeVisible();
  } finally {
    unplug();
  }
});

test('changer une règle, puis la supprimer, en le demandant', async ({ page }, info) => {
  const user = await signUp(page);
  const unplug = plugIn(await user.addDevice('Sonde', (await user.addPlace('Cave')).id));
  page.on('close', unplug);   // la page se ferme à la fin de l'essai
  await page.goto('/devices');
  await addKey(page, 'sk-essai-valide-0123456789wxyz');
  // Une mesure ne se surveille qu'une fois envoyée par la carte.
  await openRuleWithMeasures(page);
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Nom').fill('Cave chaude');
  await dialog.getByRole('button', { name: 'Une mesure dépasse une valeur' }).click();
  await dialog.getByLabel('Mesure', { exact: true }).selectOption({ label: 'Température' });
  await dialog.getByLabel('Seuil (°C)').fill('15');
  await dialog.getByRole('button', { name: 'Ajouter' }).click();
  await expect(dialog).toBeHidden();

  await page.getByRole('button', { name: 'Assistant', exact: true }).click();
  const panel = page.getByRole('region', { name: 'Assistant' });
  await panel.getByRole('button', { name: "J'ai compris" }).click();
  const ask = async (question: string) => {
    await panel.getByLabel('Votre question').fill(question);
    await panel.getByLabel('Votre question').press('Enter');
  };
  await ask('Passe la règle de la cave à 12 °C');
  const card = panel.getByRole('group', { name: 'Modification proposée : Cave chaude' });
  await expect(card).toContainText(/Avant\s: Température au-dessus de 15 °C.*Après\s: Température au-dessus de 12 °C/, { timeout: 15_000 });
  expect(await page.evaluate(() => document.documentElement.scrollWidth - innerWidth)).toBeLessThanOrEqual(0);
  if (process.env['SHOTS']) await card.screenshot({ path: `${process.env['SHOTS']}/regle-modifiee-${info.project.name}.png` });
  await card.getByRole('button', { name: 'Modifier la règle' }).click();
  await expect(card.getByText('Règle modifiée.')).toBeVisible();

  await ask('Supprime la règle de la cave');
  const removal = panel.getByRole('group', { name: 'Suppression proposée : Cave chaude' });
  await expect(removal).toContainText('Température au-dessus de 12 °C', { timeout: 15_000 });
  await expect(removal).toContainText("C'est définitif.");
  if (process.env['SHOTS']) await removal.screenshot({ path: `${process.env['SHOTS']}/regle-supprimee-${info.project.name}.png` });
  await removal.getByRole('button', { name: 'Supprimer' }).click();
  await expect(removal.getByText('Règle supprimée.')).toBeVisible();

  // La page des alertes, ouverte derrière, suit.
  await panel.getByRole('button', { name: 'Fermer' }).click();
  await expect(page.getByText('Kiwibi ne vous prévient encore de rien')).toBeVisible();
});

test("choisir d'être tutoyé par l'assistant", async ({ page }, info) => {
  await signUp(page);
  await page.goto('/account?tab=apps');
  const card = page.getByRole('region', { name: 'Assistant', exact: true });
  await expect(page.getByRole('region', { name: 'Applications reliées' })).toBeVisible();
  await expect(card).toBeHidden();   // pas de clé, pas d'assistant, pas de réglage

  await addKey(page, 'sk-essai-valide-0123456789wxyz');
  await page.goto('/account?tab=apps');
  await expect(card.getByLabel('En vous vouvoyant')).toBeChecked();
  await card.getByLabel('En vous tutoyant').check();
  await card.getByRole('button', { name: 'Enregistrer' }).click();
  await expect(card.getByText('Choix enregistré.')).toBeVisible();
  if (process.env['SHOTS']) await card.screenshot({ path: `${process.env['SHOTS']}/ton-${info.project.name}.png` });
  await page.reload();
  await expect(card.getByLabel('En vous tutoyant')).toBeChecked();
});

test("une commande demandée à l'assistant part sans accord si la personne l'a choisi", async ({ page }, info) => {
  test.slow();   // la carte se branche, puis répond
  const user = await signUp(page);
  const lamp = await user.addDevice('Lampe', (await user.addPlace('Atelier')).id);
  const unplug = plugIn(lamp);
  try {
    await page.goto('/devices');
    await addKey(page, 'sk-essai-valide-0123456789wxyz');
    await page.goto('/account?tab=apps');
    const choices = page.getByRole('region', { name: 'Assistant', exact: true });
    await expect(page.getByLabel("Permettre l'envoi sans accord")).toBeChecked();
    const auto = choices.getByLabel("Envoyer sans me demander les commandes que je demande à l'assistant");
    await expect(auto).not.toBeChecked();
    await auto.check();
    await choices.getByRole('button', { name: 'Enregistrer' }).click();
    await expect(choices.getByText('Choix enregistré.')).toBeVisible();
    if (process.env['SHOTS']) await choices.screenshot({ path: `${process.env['SHOTS']}/envoi-automatique-${info.project.name}.png` });

    await page.goto('/devices/' + lamp.deviceId);
    await expect(page.getByText('En ligne').first()).toBeVisible({ timeout: 15_000 });
    await page.getByRole('button', { name: 'Assistant', exact: true }).click();
    const panel = page.getByRole('region', { name: 'Assistant' });
    await panel.getByRole('button', { name: "J'ai compris" }).click();
    await panel.getByLabel('Votre question').fill('Allume la lampe');
    await panel.getByLabel('Votre question').press('Enter');
    const card = panel.getByRole('group', { name: /^Commande envoyée automatiquement/ });
    await expect(card.getByText("C'est fait, l'appareil l'a confirmé.")).toBeVisible({ timeout: 15_000 });
    await expect(card.getByRole('button')).toHaveCount(0);
    if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/commande-automatique-${info.project.name}.png` });
  } finally {
    unplug();
  }
});

test("un fichier Excel préparé par l'assistant se télécharge sous sa réponse", async ({ page }, info) => {
  const user = await signUp(page);
  await user.addDevice('Sonde', (await user.addPlace('Serre')).id);
  await page.goto('/devices');
  await addKey(page, 'sk-essai-valide-0123456789wxyz');
  await page.getByRole('button', { name: 'Assistant', exact: true }).click();
  const panel = page.getByRole('region', { name: 'Assistant' });
  await panel.getByRole('button', { name: "J'ai compris" }).click();
  await panel.getByLabel('Votre question').fill('Fais-moi un Excel de mes appareils');
  await panel.getByLabel('Votre question').press('Enter');

  const card = panel.getByRole('group', { name: /^Fichier Excel\s: Kiwibi - Appareils - \d{4}-\d{2}-\d{2}\.xlsx$/ });
  await expect(card.getByText('1 ligne')).toBeVisible({ timeout: 15_000 });
  await expect(panel.getByText('Le fichier est prêt, sous ma réponse.')).toBeVisible();
  if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/fichier-excel-${info.project.name}.png` });
  const [download] = await Promise.all([page.waitForEvent('download'), card.getByRole('button', { name: 'Télécharger' }).click()]);
  expect(download.suggestedFilename()).toMatch(/^Kiwibi - Appareils - \d{4}-\d{2}-\d{2}\.xlsx$/);
});
