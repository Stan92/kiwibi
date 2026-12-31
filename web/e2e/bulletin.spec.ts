import { expect, test } from '@playwright/test';
import { setTime, signUp, timeOf } from './kiwibi';

test('demander son bulletin, puis y renoncer', async ({ page }) => {
  await signUp(page);
  await page.goto('/account?tab=notifications');
  const card = page.getByRole('region', { name: 'Bulletin' });
  const rhythm = card.getByLabel('Le recevoir');
  await expect(rhythm).toBeEnabled();
  await expect(rhythm).toHaveValue('never');
  await expect(card.getByRole('group', { name: 'Heure du bulletin' })).toHaveCount(0);

  await rhythm.selectOption('weekly');
  await card.getByLabel('Jour', { exact: true }).selectOption('Dimanche');
  await setTime(card.getByRole('group', { name: 'Heure du bulletin' }), '18:30');
  await card.getByRole('button', { name: 'Enregistrer' }).click();
  await expect(card.getByRole('status')).toContainText('Choix enregistré.');
  await expect(card).toContainText(/Prochain\s: dimanche .* à 18:30/);

  await page.reload();
  await expect(rhythm).toHaveValue('weekly');
  await expect.poll(() => timeOf(card.getByRole('group', { name: 'Heure du bulletin' }))).toBe('18:30');
  if (process.env['SHOTS']) {
    await card.scrollIntoViewIfNeeded();
    await page.screenshot({ path: `${process.env['SHOTS']}/bulletin-${test.info().project.name}.png` });
  }
  await rhythm.selectOption('never');
  await card.getByRole('button', { name: 'Enregistrer' }).click();
  await expect(card.getByRole('status')).toContainText('Choix enregistré.');
  await page.reload();
  await expect(rhythm).toBeEnabled();
  await expect(rhythm).toHaveValue('never');
});
