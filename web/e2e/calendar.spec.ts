import { expect, test } from '@playwright/test';
import { openTab, plugIn, signUp } from './kiwibi';

test('le calendrier montre les commandes programmées, signale celles qui se contredisent et en saute une', async ({ page }, info) => {
  const user = await signUp(page);
  const lamp = await user.addDevice('Lampe', (await user.addPlace('Salon')).id);
  const unplug = plugIn(lamp);
  try {
    // Allumer et éteindre à la même minute : une contradiction. La carte doit d'abord avoir dit ce qu'elle sait faire.
    await expect(() => user.addSchedule(lamp.deviceId, 'switch', { state: 'on' }, '1234567', '22:00')).toPass({ timeout: 30_000 });
    await user.addSchedule(lamp.deviceId, 'switch', { state: 'off' }, '1234567', '22:00');

    // Depuis la page de l'appareil, le lien ouvre le calendrier filtré sur lui.
    await page.goto(`/devices/${lamp.deviceId}`);
    await openTab(page, 'Automatismes');
    await page.getByRole('link', { name: 'Voir dans le calendrier' }).click();
    await expect(page).toHaveURL(/tab=calendar/);
    await expect(page.getByLabel('Appareil')).toHaveValue(lamp.deviceId);

    // Un bouton enfoncé compte comme un filtre ; « Tout effacer » les retire tous.
    const mine = page.getByRole('button', { name: 'Seulement les miennes' });
    await mine.click();
    await expect(mine).toHaveAttribute('aria-pressed', 'true');
    if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/calendrier-filtres-${info.project.name}.png` });
    await page.getByRole('button', { name: 'Tout effacer' }).click();
    await expect(mine).toHaveAttribute('aria-pressed', 'false');
    await expect(page.getByLabel('Appareil')).toHaveValue('');

    // Demain : 22:00 est toujours à venir, quelle que soit l'heure de l'essai.
    await page.getByRole('button', { name: 'Jour', exact: true }).click();
    await page.getByRole('button', { name: 'Après' }).click();
    const times = page.getByRole('button', { name: /22:00, Lampe/ });
    await expect(times).toHaveCount(2);
    await expect(times.first()).toContainText('En même temps que');
    if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/calendrier-jour-${info.project.name}.png`, fullPage: true });

    await times.first().click();
    const detail = page.getByRole('region', { name: 'La fois choisie' });
    await expect(detail).toContainText('Prévue');
    await detail.getByRole('button', { name: 'Sauter cette fois' }).click();
    await expect(detail).toContainText('Sera sautée');
    // Sautée, elle ne contredit plus l'autre.
    await expect(times.filter({ hasText: 'En même temps que' })).toHaveCount(0);
    await detail.getByRole('button', { name: 'Ne plus sauter' }).click();
    await expect(detail).toContainText('Prévue');
    await expect(times.filter({ hasText: 'En même temps que' })).toHaveCount(2);

    // Le mois et la semaine : les fois de chaque jour (programmées tous les jours).
    await page.getByRole('button', { name: 'Mois' }).click();
    await expect(detail).toBeHidden();   // une autre vue ferme la fiche
    await expect(times.first()).toBeVisible();
    if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/calendrier-mois-${info.project.name}.png`, fullPage: true });
    await page.getByRole('button', { name: 'Semaine' }).click();
    await expect(times.first()).toBeVisible();
    // La fiche s'ouvre à côté, reste dans la page, et Échap la ferme en rendant la main à la fois touchée.
    // La semaine relue peut en ajouter avant elle : c'est bien celle-ci que l'on suit, pas « la première ».
    const touched = page.locator(`[data-key="${await times.first().getAttribute('data-key')}"]`);
    await touched.click();
    await expect(detail).toBeInViewport({ ratio: .99 });   // à un arrondi de pixel près
    if (process.env['SHOTS']) { await page.waitForTimeout(300); await page.screenshot({ path: `${process.env['SHOTS']}/calendrier-fiche-${info.project.name}.png` }); }
    await page.keyboard.press('Escape');
    await expect(detail).toBeHidden();
    await expect(touched).toBeFocused();
    if (info.project.name !== 'mobile') {
      await expect(times.first()).toBeVisible();
      await expect(page.getByRole('button', { name: 'Semaine' })).toHaveAttribute('aria-pressed', 'true');
      await expect(page.getByRole('button', { name: 'Mois' })).toHaveAttribute('aria-pressed', 'false');
      if (process.env['SHOTS']) { await page.addStyleTag({ content: 'kiwibi-toasts { display: none !important; }' }); await page.waitForTimeout(500); }
      if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/calendrier-semaine-${info.project.name}.png`, fullPage: true });
    }
    expect(await page.evaluate(() => document.documentElement.scrollWidth - innerWidth)).toBeLessThanOrEqual(0);
  } finally {
    unplug();
  }
});
