import { Page, expect, test } from '@playwright/test';
import { plugIn, signUp } from './kiwibi';

const shot = async (page: Page, name: string) => {
  if (!process.env['SHOTS']) return;
  await page.waitForTimeout(500);
  await page.screenshot({ path: `${process.env['SHOTS']}/${name}-${test.info().project.name}.png`, fullPage: true });
};

test('revoir un moment : le curseur dit ce que faisait la maison, et ce qui s’y passait', async ({ page }) => {
  test.slow();   // la carte se branche
  const user = await signUp(page);
  const place = (await user.addPlace('Maison')).id;
  const card = await user.addDevice('Station', place);
  const unplug = plugIn(card);
  try {
    await page.goto('/places');
    await page.getByRole('button', { name: 'Autres actions pour Maison' }).click();
    await page.getByRole('link', { name: 'Revoir un moment, Maison' }).click();
    await expect(page.getByRole('heading', { name: 'Revoir un moment' })).toBeVisible();

    // Aujourd'hui, à l'instant : en direct.
    const then = page.getByRole('region', { name: 'À ce moment-là' });
    const temperature = then.getByRole('button', { name: /Station · Température/ });
    await expect(temperature).toContainText('°C', { timeout: 40_000 });
    await expect(page.getByRole('button', { name: 'Jour suivant' })).toBeDisabled();
    await expect(page.getByRole('region', { name: 'Autour de ce moment' })).toContainText('En ligne');
    await then.getByRole('button', { name: /Station · Humidité/ }).click();
    await expect(page.getByRole('region', { name: 'Courbe' })).toContainText('Humidité');
    await shot(page, 'moment-direct');

    // Minuit : pas encore de mesure, et rien autour. « Suivant » mène au premier repère.
    const slider = page.getByRole('slider', { name: 'Heure' });
    await slider.fill('0');
    await expect(slider).toHaveAttribute('aria-valuetext', '00:00');
    if (new Date().getHours() > 0) await expect(temperature).toContainText('Pas de mesure');
    await expect(page.getByRole('button', { name: 'Précédent', exact: true })).toBeDisabled();
    await page.getByRole('button', { name: 'Suivant', exact: true }).click();
    await expect(slider).not.toHaveValue('0');
    await expect(page.getByRole('region', { name: 'Autour de ce moment' })).toContainText('En ligne');

    // L'avenir n'a rien à montrer : le curseur s'arrête à maintenant.
    const reached = +(await slider.inputValue());
    await slider.fill(`${await slider.getAttribute('max')}`);
    expect(+(await slider.inputValue())).toBeLessThanOrEqual(reached + 5);

    // La veille ne sait rien ; l'adresse redonne ce moment.
    await page.getByRole('button', { name: 'Jour précédent' }).click();
    await expect(then).toContainText('Ni mesure, ni porte, ni détecteur ce jour-là.');
    await expect(page.getByRole('region', { name: 'Autour de ce moment' })).toContainText('Rien dans les 15 minutes');
    await expect(page).toHaveURL(/\/moments\?place=.*at=/);
    const [day, minute] = [await page.getByLabel('Jour', { exact: true }).inputValue(), await slider.inputValue()];
    await page.reload();
    await expect(page.getByLabel('Jour', { exact: true })).toHaveValue(day);
    await expect(slider).toHaveValue(minute);
    await shot(page, 'moment-vide');

    // Depuis le journal d'un appareil, l'heure d'un événement mène au même endroit.
    await page.goto(`/devices/${card.deviceId}?tab=journal`);
    await page.getByRole('link', { name: /^Revoir ce moment/ }).first().click();
    await expect(temperature).toBeVisible();
    await expect(page.getByRole('region', { name: 'Autour de ce moment' })).toContainText('En ligne');
  } finally {
    unplug();
  }
});
