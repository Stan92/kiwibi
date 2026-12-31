import { expect, test } from '@playwright/test';
import { openRuleWithMeasures, plugIn, setTime, signUp } from './kiwibi';

const shot = async (page: import('@playwright/test').Page, name: string) => {
  if (!process.env['SHOTS']) return;
  // Les couleurs changent en douceur : attendre qu'elles soient posées.
  await page.waitForTimeout(400);
  await page.screenshot({ path: `${process.env['SHOTS']}/${name}-${test.info().project.name}.png`, fullPage: true });
};

test('être prévenu d\'une mesure qui change vite, même la nuit', async ({ page }) => {
  const user = await signUp(page);
  const unplug = plugIn(await user.addDevice('Congélateur', (await user.addPlace('Maison')).id));
  page.on('close', unplug);
  await openRuleWithMeasures(page);
  const dialog = page.getByRole('dialog');
  await dialog.getByRole('button', { name: 'Une mesure change vite' }).click();
  await dialog.getByLabel('Mesure', { exact: true }).selectOption({ label: 'Température' });
  // La carte vient d'arriver : Kiwibi ne prétend pas savoir ce qui est habituel.
  await expect(dialog.getByText("Moins d'un jour de mesures")).toBeVisible();
  await dialog.getByLabel('De combien (°C)').fill('3');
  await dialog.getByRole('switch', { name: 'Alerte urgente' }).check();
  await expect(dialog.getByText('Maison : Température qui monte de 3 °C en 1 heure')).toBeVisible();
  await expect(dialog.getByText("n'est pas une alarme de sécurité")).toBeVisible();
  await shot(page, 'variation-haut');
  if (process.env['SHOTS']) {
    await page.evaluate(() => document.documentElement.setAttribute('data-bs-theme', 'dark'));
    await shot(page, 'variation-sombre');
    await page.evaluate(() => document.documentElement.removeAttribute('data-bs-theme'));
  }
  await dialog.getByRole('button', { name: 'Baisse' }).click();
  await dialog.getByLabel('En combien de temps').selectOption({ label: '30 minutes' });
  await dialog.getByRole('button', { name: 'Ajouter' }).click();
  await expect(dialog).toBeHidden();
  const rule = page.getByRole('row').filter({ hasText: 'baisse de 3 °C en 30 minutes' });
  await expect(rule).toContainText('Urgente');
  await rule.getByRole('button', { name: /Température/ }).first().click();
  await expect(dialog.getByRole('button', { name: 'Baisse' })).toHaveAttribute('aria-pressed', 'true');
  await expect(dialog.getByLabel('En combien de temps').locator('option:checked')).toHaveText('30 minutes');
  await expect(dialog.getByRole('switch', { name: 'Alerte urgente' })).toBeChecked();
  await dialog.getByRole('button', { name: 'Annuler' }).click();
  await expect(dialog).toBeHidden();

  // Chacun voit ce qui peut le réveiller, et le refuse pour lui seul.
  await page.goto('/account?tab=notifications');
  const card = page.getByRole('region', { name: 'Heures calmes' });
  await expect(card.getByRole('switch')).toHaveCount(0);
  await setTime(card.getByRole('group', { name: 'Début des heures calmes' }), '22:00');
  await setTime(card.getByRole('group', { name: 'Fin des heures calmes' }), '07:00');
  await expect(card.getByText('Une règle urgente peut vous prévenir quand même')).toBeVisible();
  const choice = card.getByRole('switch', { name: 'Recevoir les alertes urgentes pendant ces heures' });
  await expect(choice).toBeChecked();
  await shot(page, 'heures-calmes');
  await choice.uncheck();
  await card.getByRole('button', { name: 'Enregistrer' }).click();
  await expect(card.getByRole('status')).toContainText('Choix enregistrés.');
  await page.reload();
  await expect(choice).not.toBeChecked();
});

test('une coupure de plusieurs appareils ne fait qu\'une ligne', async ({ page }) => {
  await signUp(page);
  // Il faudrait plusieurs minutes de vraie coupure : le serveur a ses propres essais, ici seul l'affichage compte.
  const alert = (id: string, more: object) => ({
    id, ruleName: 'Muet', kind: 'offline', signal: null, comparison: null, threshold: null, deviceId: 'a', deviceName: 'Cave', placeName: 'Maison',
    since: '2026-12-30T14:02:00Z', openedAt: '2026-12-30T14:05:00Z', closedAt: null, value: null, count: 1, ...more,
  });
  const outage = { id: 'o', since: '2026-12-30T14:02:00Z', endedAt: null, total: 3, whole: true, cause: 'unknown',
    devices: ['Cave', 'Grenier', 'Salon'].map((name) => ({ id: name, name })) };
  const items = [
    alert('1', { outage }),
    alert('2', { outage: { ...outage, endedAt: '2026-12-30T14:47:00Z', cause: 'network' }, closedAt: '2026-12-30T14:47:00Z' }),
    alert('3', { kind: 'change', ruleName: 'Se réchauffe vite', signal: 'temperature', comparison: 'above', threshold: 3, minutes: 60, before: -18.2, value: -14.1, urgent: true, deviceName: 'Congélateur' }),
  ];
  await page.route('**/api/alerts?*', (route) => route.fulfill({ json: { items, total: 3, number: 1, size: 10 } }));
  await page.goto('/alerts');
  const row = page.getByRole('listitem').filter({ hasText: 'Maison : 3 appareils ne répondent plus' });
  await expect(row).toContainText('sans doute Internet ou le courant');
  await expect(row.getByRole('link', { name: 'Grenier' })).toBeHidden();
  await row.getByText('Voir les 3 appareils').click();
  await expect(row.getByRole('link', { name: 'Grenier' })).toBeVisible();
  await expect(page.getByRole('listitem').filter({ hasText: "Maison : 3 appareils n'ont pas répondu" })).toContainText("Sans doute une coupure d'Internet");
  await expect(page.getByText('-18,2 °C → -14,1 °C en moins de 1 heure')).toBeVisible();
  await shot(page, 'coupure');
  if (process.env['SHOTS']) {
    await page.evaluate(() => document.documentElement.setAttribute('data-bs-theme', 'dark'));
    await shot(page, 'coupure-sombre');
    await page.evaluate(() => document.documentElement.removeAttribute('data-bs-theme'));
  }
  // Les mêmes lignes en anglais.
  await page.getByRole('button', { name: 'Langue' }).click();
  await page.getByRole('menuitemradio', { name: 'English' }).click();
  await expect(page.getByText('3 devices have stopped responding')).toBeVisible();
  await expect(page.getByText('in less than 1 hour')).toBeVisible();
  await shot(page, 'coupure-anglais');
});
