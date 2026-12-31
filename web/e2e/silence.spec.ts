import { expect, test, Page } from '@playwright/test';
import { choose, openIdea, plugIn, setTime, signUp, timeOf } from './kiwibi';

const shot = async (page: Page, name: string, at?: string) => {
  if (!process.env['SHOTS']) return;
  if (at) await page.getByRole('dialog').getByText(at).first().scrollIntoViewIfNeeded();
  await page.waitForTimeout(400);
  await page.screenshot({ path: `${process.env['SHOTS']}/${name}-${test.info().project.name}.png` });
};

test('veiller sur un proche, avec son accord, et dire quand la maison est vide', async ({ page }) => {
  test.slow();   // la carte se branche
  const user = await signUp(page);
  await user.addPlace('Bureau');
  const unplug = plugIn(await user.addDevice('Portes', (await user.addPlace('Chez Mamie')).id), '../tools/Kiwibi.Simulator/contrat-portes.json');
  try {
    const dialog = page.getByRole('dialog');
    await openIdea(page, 'Veiller sur un proche', '/alerts');

    // Le lieu qui a des détecteurs, en entier, et une journée sans la nuit.
    await expect(dialog.getByLabel('Lieu surveillé').locator('option:checked')).toHaveText('Chez Mamie');
    await expect(dialog.getByRole('button', { name: 'Aucun signe' })).toHaveAttribute('aria-pressed', 'true');
    await expect(dialog.getByText('Un seul signe, où que ce soit dans ce lieu')).toBeVisible();
    await expect(dialog.getByText('jamais de message avant 12:00')).toBeVisible();
    await expect(dialog.getByText('Moins de trois jours de signes')).toBeVisible();
    const signs = dialog.getByRole('group', { name: 'Ce qui compte comme un signe' });
    const doors = signs.getByRole('switch');
    await expect(doors.first()).toBeChecked();
    expect(await doors.count()).toBeGreaterThan(1);
    await shot(page, 'signe-haut');
    await shot(page, 'signe-milieu', 'Ce qui compte');
    await doors.first().uncheck();

    await dialog.getByRole('button', { name: '6 heures' }).click();
    await setTime(dialog.getByRole('group', { name: 'Fin de la surveillance' }), '22:00');
    await expect(dialog.getByText('Chez Mamie : Aucun signe pendant 6 heures, entre 08:00 et 22:00')).toBeVisible();

    // Sans l'accord de la personne, rien ne s'enregistre.
    const consent = dialog.getByRole('switch', { name: "La personne qui vit ici est au courant et d'accord" });
    await expect(consent).not.toBeChecked();
    await dialog.getByRole('button', { name: 'Ajouter' }).click();
    await expect(dialog.getByRole('alert')).toContainText("au courant et d'accord");
    await shot(page, 'signe-accord', 'Nécessaire pour');
    await consent.check();
    await dialog.getByRole('button', { name: 'Ajouter' }).click();
    await expect(dialog).toBeHidden();

    const rule = page.getByRole('row').filter({ hasText: 'Aucun signe pendant 6 heures' });
    await expect(rule).toContainText('Chez Mamie');
    const name = await rule.getByRole('button').first().innerText();

    // Rouverte : les mêmes choix, et l'accord déjà noté.
    await choose(rule, 'Modifier ' + name);
    await expect(dialog.getByText('Accord de la personne noté par')).toBeVisible();
    await expect(consent).toHaveCount(0);
    await expect(doors.first()).not.toBeChecked();
    expect(await timeOf(dialog.getByRole('group', { name: 'Fin de la surveillance' }))).toBe('22:00');
    // Une autre durée ne redemande pas l'accord ; un autre lieu, si : quelqu'un d'autre y vit peut-être.
    await dialog.getByRole('button', { name: 'Autre', exact: true }).click();
    await dialog.getByLabel('Durée en heures').fill('5');
    await dialog.getByLabel('Lieu surveillé').selectOption({ label: 'Bureau' });
    await expect(dialog.getByText('Il faut ici un détecteur')).toBeVisible();
    await dialog.getByLabel('Lieu surveillé').selectOption({ label: 'Chez Mamie' });
    await expect(dialog.getByText('Accord de la personne noté par')).toBeVisible();
    await dialog.getByRole('button', { name: 'Enregistrer' }).click();
    await expect(dialog).toBeHidden();
    const changed = page.getByRole('row').filter({ hasText: 'Aucun signe pendant 5 heures' });
    await expect(changed).toBeVisible();

    await choose(changed, `${name} : personne à la maison`);
    await shot(page, 'signe-absence');
    await dialog.getByRole('button', { name: /^Demain matin/ }).click();
    await expect(dialog).toBeHidden();
    await expect(changed).toContainText('Personne à la maison. Retour : Demain à 07:00');
    await shot(page, 'signe-regle');
    await choose(changed, `${name} : quelqu'un est revenu`);
    await dialog.getByRole('button', { name: 'Reprendre' }).click();
    await expect(dialog).toBeHidden();
    await expect(changed).not.toContainText('Personne à la maison');
  } finally {
    unplug();
  }
});

test('« aucun signe » et « on ne sait plus » ne se confondent pas', async ({ page }) => {
  await signUp(page);
  // Il faudrait des heures de vrai silence : le serveur a ses propres essais, ici seul l'affichage compte.
  const alert = (id: string, more: object) => ({
    id, ruleName: 'Mamie', kind: 'silence', signal: null, comparison: null, threshold: null, deviceId: 'a', deviceName: 'Carte du couloir', placeName: 'Chez Mamie',
    since: '2026-12-30T08:12:00Z', openedAt: '2026-12-30T12:12:00Z', closedAt: null, value: null, count: 0, elementName: 'Couloir', ...more,
  });
  const items = [alert('1', {}), alert('2', { blind: true, elementName: null })];
  await page.route('**/api/alerts?*', (route) => route.fulfill({ json: { items, total: 2, number: 1, size: 10 } }));
  await page.goto('/alerts');
  const list = page.getByRole('region', { name: 'Alertes en cours' });
  await expect(list).toContainText('Aucun signe. Le dernier : Couloir');
  await expect(list).toContainText('Cela ne dit rien de la personne');
  await expect(list).toContainText('Chez Mamie');
  await expect(list).not.toContainText('Carte du couloir');
  await shot(page, 'signe-alertes');
});
