import { Page, expect, test } from '@playwright/test';
import { goTo, signUp } from './kiwibi';

const shot = async (page: Page, name: string) => {
  if (!process.env['SHOTS']) return;
  await page.waitForTimeout(500);
  await page.screenshot({ path: `${process.env['SHOTS']}/${name}-${test.info().project.name}.png`, fullPage: true });
};

test('le mode de la maison se règle, se change, et retient alertes et automatismes', async ({ page, browser }) => {
  test.slow();
  const user = await signUp(page);
  const home = (await user.addPlace('Maison')).id;
  const sensor = await user.addDevice('Capteur', home);
  const dialog = page.getByRole('dialog');

  // Rien sur l'accueil tant que personne ne s'en sert.
  await page.goto('/dashboard');
  await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
  await expect(page.getByRole('group', { name: 'Mode de la maison' })).toHaveCount(0);

  await goTo(page, 'Modes de la maison');
  const card = page.getByRole('region', { name: 'Maison', exact: true });
  await card.getByRole('switch', { name: 'Se servir des modes ici' }).check();
  await expect(card.getByRole('button', { name: 'Régler « Absent »' })).toBeVisible();
  await card.getByRole('button', { name: 'Régler « Nuit »' }).click();
  await dialog.getByRole('switch', { name: 'Passer en « Nuit » tout seul' }).check();
  await shot(page, 'mode-nuit');
  await dialog.getByRole('button', { name: 'Enregistrer' }).click();
  await expect(dialog).toBeHidden();
  await expect(card).toContainText('De 23:00 à 07:00, tous les jours');

  // Une règle qui ne surveille qu'en « Absent ».
  await page.goto('/alerts');
  await page.getByRole('button', { name: 'Ajouter une règle' }).click();
  await dialog.getByRole('button', { name: 'Un appareil ne répond plus' }).click();
  const only = dialog.getByRole('group', { name: 'Seulement quand la maison est en' });
  await only.getByRole('button', { name: 'Absent' }).click();
  await expect(only.getByRole('button', { name: 'Absent' })).toHaveAttribute('aria-pressed', 'true');
  await shot(page, 'mode-alerte');
  await dialog.getByRole('button', { name: 'Ajouter', exact: true }).click();
  await expect(dialog).toBeHidden();
  await expect(page.getByText(/seulement en Absent/).first()).toBeVisible();

  // Un automatisme qui part en passant en « Absent », et ramène à « Nuit ».
  await page.goto('/automations/new');
  const flow = page.getByRole('region', { name: 'Réglage du scénario' });
  const when = page.getByRole('region', { name: 'Quand' });
  await when.getByRole('button', { name: 'Le mode de la maison' }).click();
  await when.getByRole('group', { name: 'Quand la maison passe en' }).getByRole('button', { name: 'Vacances' }).click();
  await shot(page, 'mode-quand');
  await when.getByRole('button', { name: 'OK' }).click();
  await flow.getByRole('button', { name: /^Alors/ }).click();
  await page.getByRole('region', { name: 'Ajouter une étape' }).getByRole('button', { name: 'Changer le mode de la maison' }).click();
  const then = page.getByRole('region', { name: 'Changer le mode de la maison' });
  await then.getByRole('group', { name: 'La maison passe en' }).getByRole('button', { name: 'Absent' }).click();
  await then.getByRole('button', { name: 'OK' }).click();
  await flow.getByLabel('Nom du scénario').fill('Départ');
  await expect(flow.getByRole('status')).toContainText('« Maison » passe en « Vacances »');
  await shot(page, 'mode-scenario');
  await flow.getByRole('button', { name: 'Enregistrer' }).click();
  await expect(page.getByRole('listitem', { name: 'Départ' })).toBeVisible();

  // « Seulement si » : le mode, plutôt qu'un moment.
  await page.goto(`/automations/new?device=${sensor.deviceId}`);
  await when.getByRole('button', { name: 'OK' }).click();
  await flow.getByRole('button', { name: /^Alors/ }).click();
  await page.getByRole('region', { name: 'Ajouter une étape' }).getByRole('button', { name: 'Seulement si…' }).click();
  const limit = page.getByRole('region', { name: 'Seulement si' });
  await limit.getByRole('button', { name: 'Le mode', exact: true }).click();
  await limit.getByRole('button', { name: 'Nuit' }).click();
  await shot(page, 'mode-seulement-si');
  await expect(limit.getByRole('group', { name: 'La maison est en' }).locator('[aria-pressed="true"]')).toHaveCount(2);

  // Sur l'accueil : ce qui va se passer, puis le changement.
  page.on('dialog', (box) => void box.accept());
  await page.goto('/dashboard');
  if (await dialog.isVisible()) await dialog.getByRole('button', { name: 'Quitter' }).click();
  const row = page.getByRole('group', { name: 'Mode de la maison' });
  await expect(row.getByRole('button', { name: 'Présent' })).toHaveAttribute('aria-pressed', 'true');
  await shot(page, 'mode-accueil');
  await row.getByRole('button', { name: 'Absent' }).click();
  await expect(dialog).toContainText('1 alerte se met à surveiller');
  await shot(page, 'mode-changer');
  await dialog.getByRole('button', { name: 'Changer de mode' }).click();
  await expect(dialog).toBeHidden();
  await expect(row.getByRole('button', { name: 'Absent' })).toHaveAttribute('aria-pressed', 'true');

  await page.goto('/modes');
  await expect(card.getByRole('listitem').filter({ hasText: 'Absent' })).toContainText('1 alerte');
  await card.getByRole('button', { name: 'Derniers changements' }).click();
  await expect(card).toContainText('par Dominique Durand');
  await shot(page, 'mode-reglages');
  // Une règle s'en sert encore : l'interrupteur reste allumé, et Kiwibi dit laquelle.
  await card.getByRole('switch', { name: 'Se servir des modes ici' }).click();
  await expect(page.getByText(/Des réglages se servent encore du mode/)).toBeVisible();
  await expect(card.getByRole('switch', { name: 'Se servir des modes ici' })).toBeChecked();

  // Sur une tablette : cinq secondes pour se raviser.
  const wall = await user.addWall('Entrée', [], { commands: true, widgets: [{ kind: 'mode', size: 2, placeId: home }] });
  const tablet = await (await browser.newContext()).newPage();
  try {
    await tablet.goto(wall.address);
    const buttons = tablet.getByRole('group', { name: 'Mode de la maison : Maison' });
    await buttons.getByRole('button', { name: 'Présent' }).click();
    await shot(tablet, 'mode-mural');
    await tablet.getByRole('button', { name: 'Annuler' }).click();
    await expect(buttons.getByRole('button', { name: 'Absent' })).toHaveAttribute('aria-pressed', 'true');
    await buttons.getByRole('button', { name: 'Présent' }).click();
    await expect(buttons.getByRole('button', { name: 'Présent' })).toHaveAttribute('aria-pressed', 'true', { timeout: 15_000 });
  } finally {
    await tablet.context().close();
  }
  await page.goto('/dashboard');
  await expect(row.getByRole('button', { name: 'Présent' })).toHaveAttribute('aria-pressed', 'true');
});
