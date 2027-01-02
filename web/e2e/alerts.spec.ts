import { expect, test } from '@playwright/test';
import { choose, described, goTo, openRule, openRuleWithMeasures, openTab, plugIn, setTime, signUp, timeOf } from './kiwibi';

test('créer une règle, voir son alerte arriver, puis la suspendre', async ({ page }) => {
  test.slow();   // la carte se branche, et les alertes ne sont cherchées que toutes les dix secondes
  const account = await signUp(page);
  const access = await account.addDevice('Salon', (await account.addPlace('Maison')).id);
  await page.goto('/dashboard');
  await goTo(page, 'Alertes');
  await expect(page.getByText('Aucune alerte en cours : tout va bien.')).toBeVisible();
  await expect(page.getByText('Kiwibi ne vous prévient encore de rien')).toBeVisible();

  const dialog = page.getByRole('dialog');
  // Tant que la carte n'a rien envoyé, le lieu n'a aucune mesure à surveiller.
  await openRule(page);
  await expect(dialog.getByRole('button', { name: 'Une mesure dépasse une valeur' })).toBeDisabled();
  await expect(dialog.getByText("Les appareils de ce lieu n'ont encore envoyé ni mesure ni événement.")).toBeVisible();
  await dialog.getByRole('button', { name: 'Annuler' }).click();
  await expect(dialog).toBeHidden();

  const unplug = plugIn(access);
  try {
    // La carte a mesuré : la fenêtre, rouverte, le sait.
    await openRuleWithMeasures(page);
    await dialog.getByLabel('Nom').fill('Il fait chaud');
    await dialog.getByRole('button', { name: 'Une mesure dépasse une valeur' }).click();
    await dialog.getByLabel('Mesure', { exact: true }).selectOption({ label: 'Température' });
    // Sans seuil, le serveur refuse et la fenêtre reste ouverte.
    await dialog.getByRole('button', { name: 'Ajouter' }).click();
    await expect(dialog.getByRole('alert')).toContainText('seuil');
    await expect(dialog.getByLabel('Seuil (°C)')).toBeVisible();
    // De quoi ne pas deviner le seuil : le lieu n'a qu'une sonde, ce sont ses valeurs.
    await expect(dialog.getByText(/Ces 7 derniers jours\s: .*°C/)).toBeVisible();
    await dialog.getByLabel('Seuil (°C)').fill('5');
    // D'office, une pointe d'un instant ne dérange personne.
    await expect(dialog.getByLabel('Pendant plus de (minutes)')).toHaveValue('10');
    await dialog.getByRole('button', { name: 'Même un instant' }).click();
    await expect(dialog.getByLabel('Pendant plus de (minutes)')).toBeHidden();
    if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/creer-alerte-${test.info().project.name}.png` });
    await dialog.getByRole('button', { name: 'Ajouter' }).click();
    await expect(dialog).toBeHidden();
    const rule = page.getByRole('row').filter({ hasText: 'Il fait chaud' });
    await expect(rule).toContainText('Active');
    await expect(rule).toContainText('Température au-dessus de 5 °C');

    // Sans recharger la page : la carte mesure une vingtaine de degrés.
    const alert = page.getByRole('listitem').filter({ hasText: 'Salon' });
    await expect(alert).toContainText('(seuil : 5 °C)', { timeout: 30_000 });
    await expect(alert).toContainText('En cours');
    await expect(page.getByRole('button', { name: 'En cours (1)' })).toBeVisible();

    await choose(rule, 'Suspendre Il fait chaud');
    await dialog.getByRole('button', { name: 'Suspendre' }).click();
    await expect(dialog).toBeHidden();
    await expect(rule).toContainText('Suspendue');
    await expect(page.getByText('Aucune alerte en cours : tout va bien.')).toBeVisible({ timeout: 30_000 });
    await page.getByRole('button', { name: 'Toutes' }).click();
    await expect(alert).toContainText('Terminée le');
  } finally {
    unplug();
  }
});

test('être prévenu quand une porte reste ouverte', async ({ page }) => {
  test.slow();   // la carte se branche, et les alertes ne sont cherchées que toutes les dix secondes
  const account = await signUp(page);
  const access = await account.addDevice('Portes', (await account.addPlace('Maison')).id);
  const unplug = plugIn(access, '../tools/Kiwibi.Simulator/contrat-portes.json');
  try {
    await page.goto(`/devices/${access.deviceId}`);
    await described(page);
    await openTab(page, 'Alertes');
    await page.getByRole('button', { name: 'Ajouter une règle' }).click();
    const dialog = page.getByRole('dialog');
    await dialog.getByLabel('Nom').fill('Porte oubliée');
    await dialog.getByRole('button', { name: 'Quelque chose dure trop' }).click();
    await dialog.getByLabel('État surveillé').selectOption({ label: 'Contact' });
    await dialog.getByLabel('Quand il vaut').selectOption({ label: 'Ouverte' });
    await dialog.getByLabel('Surveiller').selectOption({ label: 'Salon' });
    await expect(dialog.getByLabel('Pendant plus de (minutes)')).toHaveValue('10');
    if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/regle-etat-${test.info().project.name}.png` });
    await dialog.getByRole('button', { name: 'Ajouter' }).click();
    await expect(dialog).toBeHidden();
    const rule = page.getByRole('row').filter({ hasText: 'Porte oubliée' });
    await expect(rule).toContainText('Salon : Ouverte pendant plus de 10 minutes');

    // Rouverte, la fenêtre montre les mêmes choix. Sans délai, l'alerte arrive au passage suivant.
    await choose(rule, 'Modifier Porte oubliée');
    await expect(dialog.getByLabel('Quand il vaut')).toHaveValue('open');
    await expect(dialog.getByLabel('Surveiller').locator('option:checked')).toHaveText('Salon');
    await dialog.getByLabel('Pendant plus de (minutes)').fill('0');
    await dialog.getByRole('button', { name: 'Enregistrer' }).click();
    await expect(dialog).toBeHidden();
    await page.goto('/alerts');
    const alert = page.getByRole('listitem').filter({ hasText: 'Portes' });
    await expect(alert).toContainText('Salon : Ouverte', { timeout: 30_000 });
    await expect(alert).toContainText('En cours');
  } finally {
    unplug();
  }
});

test('régler ses e-mails et ses heures calmes', async ({ page }) => {
  await signUp(page);
  await page.goto('/account?tab=notifications');
  const choices = page.getByRole('region', { name: 'E-mails et notifications' });
  const alerts = choices.getByRole('group', { name: 'Alertes' });
  await expect(alerts.getByLabel('E-mail')).toBeChecked();
  // Sans appareil abonné, « Téléphone » ne se choisit pas ; la corbeille ne part que par e-mail.
  await expect(alerts.getByLabel('Téléphone')).toBeDisabled();
  await expect(choices.getByText("activez d'abord les notifications")).toBeVisible();
  await expect(choices.getByRole('group', { name: 'Corbeille' })).toContainText('E-mail seulement');
  const saved = page.waitForResponse(r => r.url().endsWith('/api/me/notifications/alerts') && r.request().method() === 'PUT');
  await alerts.getByLabel('E-mail').uncheck();
  expect((await saved).status()).toBe(204);

  const card = page.getByRole('region', { name: 'Heures calmes' });
  const field = (name: string) => card.getByRole('group', { name: `${name} des heures calmes` });
  await setTime(field('Début'), '22:00');
  await card.getByRole('button', { name: 'Enregistrer' }).click();
  await expect(card.getByRole('alert')).toContainText('le début et la fin');
  await setTime(field('Fin'), '07:00');
  await card.getByRole('button', { name: 'Enregistrer' }).click();
  await expect(card.getByRole('status')).toContainText('Choix enregistrés.');

  await page.reload();
  await expect(alerts.getByLabel('E-mail')).not.toBeChecked();
  await expect(choices.getByRole('group', { name: 'Automatismes' }).getByLabel('E-mail')).toBeChecked();
  await expect.poll(() => timeOf(field('Début'))).toBe('22:00');
  await expect.poll(() => timeOf(field('Fin'))).toBe('07:00');

  await card.getByRole('button', { name: 'Aucune' }).click();
  await card.getByRole('button', { name: 'Enregistrer' }).click();
  await expect(card.getByRole('status')).toContainText('Choix enregistrés.');
  await page.reload();
  await expect(alerts.getByLabel('E-mail')).not.toBeChecked();
  await expect.poll(() => timeOf(field('Début'))).toBe('');
  if (process.env['SHOTS']) {
    await choices.scrollIntoViewIfNeeded();
    await page.screenshot({ path: `${process.env['SHOTS']}/choix-${test.info().project.name}.png`, fullPage: true });
  }
});

test("un exemple ouvre la fenêtre d'une règle déjà remplie", async ({ page }) => {
  const account = await signUp(page);
  await account.addPlace('Maison');
  await page.goto('/alerts');
  await page.getByRole('button', { name: 'Hors ligne depuis plus de 30 minutes' }).click();
  const dialog = page.getByRole('dialog');
  await expect(dialog.getByLabel('Nom')).toHaveValue('Appareil hors ligne');
  await expect(dialog.getByRole('button', { name: 'Un appareil ne répond plus' })).toHaveAttribute('aria-pressed', 'true');
  await dialog.getByRole('button', { name: 'Ajouter' }).click();
  await expect(dialog).toBeHidden();
  await expect(page.getByRole('row').filter({ hasText: 'Appareil hors ligne' })).toContainText('Hors ligne depuis plus de 30 minutes');
  // La liste n'est plus vide : les boutons reviennent dans l'en-tête.
  await expect(page.getByRole('button', { name: 'Ajouter une règle' })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Trouver une idée' })).toBeVisible();
});
