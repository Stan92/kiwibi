import { Locator, expect, test } from '@playwright/test';
import { choose, openJournal, openOrders, openTab, plugIn, signUp } from './kiwibi';

test("filtrer l'historique d'un appareil, et gérer ses alertes depuis sa page", async ({ page }, info) => {
  const account = await signUp(page);
  const access = await account.addDevice('Salon', (await account.addPlace('Maison')).id);
  const unplug = plugIn(access);
  try {
    await page.goto(`/devices/${access.deviceId}`);
    await openOrders(page);
    await page.getByRole('button', { name: 'Allumer' }).click();
    await openJournal(page, 'Événements');
    const events = page.locator('.kb-history .tab-pane.active');
    await expect(events.getByText('Marche ou arrêt : Allumer')).toBeVisible({ timeout: 15_000 });
    await expect(events.getByText('En ligne', { exact: true })).toBeVisible();

    // Par type
    // Seulement ce que cet appareil peut avoir dans son historique : il n'a jamais pris de photo.
    const kind = events.getByLabel("Type d'événement");
    await expect(kind.getByRole('option')).toHaveText(['Tous les événements', 'En ligne, hors ligne', 'Fin des commandes']);
    await kind.selectOption({ label: 'En ligne, hors ligne' });
    await expect(events.getByText('Marche ou arrêt : Allumer')).toBeHidden();
    await expect(events.getByText('En ligne', { exact: true })).toBeVisible();
    await kind.selectOption({ label: 'Fin des commandes' });
    await expect(events.getByText('Marche ou arrêt : Allumer')).toBeVisible();
    await expect(events.getByText('En ligne', { exact: true })).toBeHidden();

    // Par dates : rien hier, tout aujourd'hui
    // Le jour du navigateur (heure de Paris, playwright.config.ts), pas celui de la machine qui lance l'essai.
    const day = (offset: number) => new Date(Date.now() + offset * 86_400_000).toLocaleDateString('fr-FR', { timeZone: 'Europe/Paris' });
    const during = async (pane: Locator, from: number, to: number) => {
      const period = pane.getByLabel('Période');
      await period.fill(`${day(from)} - ${day(to)}`);
      await period.dispatchEvent('change');
    };
    await during(events, -1, -1);
    await expect(events.getByText('Aucun événement ne correspond à ces filtres.')).toBeVisible();
    await during(events, 0, 0);
    await expect(events.getByText('Marche ou arrêt : Allumer')).toBeVisible();
    await events.getByRole('button', { name: 'Tout montrer' }).click();
    await expect(events.getByText('En ligne', { exact: true })).toBeVisible();
    await expect(kind).toHaveValue('');
    await expect(events.getByLabel('Période')).toHaveValue('');

    // Les commandes
    await openOrders(page);
    await page.getByLabel('Message à afficher').fill('Le colis est arrivé');
    await page.getByRole('button', { name: 'Envoyer' }).click();
    await openJournal(page, 'Commandes envoyées');
    const commands = page.locator('.kb-history .tab-pane.active');
    await expect(commands.getByRole('row')).toHaveCount(3);
    await commands.getByLabel('Type de commande').selectOption({ label: 'Marche ou arrêt' });
    await expect(commands.getByRole('row')).toHaveCount(2);
    await expect(commands.getByRole('row').last()).toContainText('Marche ou arrêt');
    await during(commands, -2, -1);
    await expect(commands.getByText('Aucune commande ne correspond à ces filtres.')).toBeVisible();
    if (process.env['SHOTS']) {
      await commands.getByLabel('Période').click();
      await expect(page.locator('bs-daterangepicker-container')).toBeVisible();
      await page.screenshot({ path: `${process.env['SHOTS']}/historique-${info.project.name}-calendrier.png` });
      await page.keyboard.press('Escape');
    }
    await commands.getByRole('button', { name: 'Tout montrer' }).click();
    await expect(commands.getByRole('row')).toHaveCount(3);

    // Les alertes de l'appareil
    await openTab(page, 'Alertes');
    const rules = page.getByRole('region', { name: 'Alertes' });
    await expect(rules.getByText('Aucune règle ne surveille cet appareil')).toBeVisible();
    const dialog = page.getByRole('dialog');
    await rules.getByRole('button', { name: 'Ajouter une règle' }).click();
    await expect(dialog).toContainText('Appareil surveillé');
    await dialog.getByLabel('Nom').fill('Salon muet');
    await dialog.getByRole('button', { name: 'Ajouter' }).click();
    await expect(dialog).toBeHidden();
    const row = rules.getByRole('row').filter({ hasText: 'Salon muet' });
    await expect(row).toContainText('Hors ligne depuis plus de 10 minutes');
    await expect(row).toContainText('Cet appareil');

    await choose(row, 'Modifier Salon muet');
    await dialog.getByLabel('Depuis plus de (minutes)').fill('30');
    await dialog.getByRole('button', { name: 'Enregistrer' }).click();
    await expect(dialog).toBeHidden();
    await expect(row).toContainText('Hors ligne depuis plus de 30 minutes');
    if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/historique-${info.project.name}-alertes.png`, fullPage: true });

    await choose(row, 'Mettre Salon muet à la corbeille');
    await dialog.getByRole('button', { name: 'Mettre à la corbeille' }).click();
    await expect(dialog).toBeHidden();
    await expect(rules.getByText('Aucune règle ne surveille cet appareil')).toBeVisible();
  } finally {
    unplug();
  }
});
