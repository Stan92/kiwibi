import { expect, test } from '@playwright/test';
import { addKey, openOrders, plugIn, signUp } from './kiwibi';

// Un navigateur qui entend toujours la même phrase, en deux temps comme un vrai.
const listens = () => {
  class Recognizer {
    onresult: ((event: object) => void) | null = null;
    onend: (() => void) | null = null;
    start() {
      setTimeout(() => this.onresult?.({ results: [[{ transcript: 'un soleil' }]] }), 100);
      setTimeout(() => this.onresult?.({ results: [[{ transcript: 'un soleil qui sourit' }]] }), 300);
      setTimeout(() => this.onend?.(), 500);
    }
    stop() {}
    abort() {}
  }
  Object.assign(window, { SpeechRecognition: Recognizer });
};

test('dicter un dessin, le faire composer, le retoucher, puis l’envoyer', async ({ page }, info) => {
  await page.addInitScript(listens);
  const user = await signUp(page);
  const card = await user.addDevice('Compagnon', (await user.addPlace('Salon')).id);
  const unplug = plugIn(card);
  try {
    await page.goto(`/devices/${card.deviceId}`);
    await expect(page.getByText('En ligne').first()).toBeVisible({ timeout: 15_000 });
    await openOrders(page);
    await page.getByRole('tab', { name: 'Dessin' }).click();
    await expect(page.getByLabel('Zone de dessin')).toBeVisible();
    await expect(page.getByLabel('Décrire un dessin')).toBeHidden();   // pas de clé, pas d'IA

    await addKey(page, 'sk-essai-valide-0123456789wxyz');
    await page.goto(`/devices/${card.deviceId}`);
    await openOrders(page);
    await page.getByRole('tab', { name: 'Dessin' }).click();
    const form = page.locator('form').filter({ has: page.getByLabel('Zone de dessin') });
    const field = form.getByLabel('Décrire un dessin');
    await form.getByRole('button', { name: 'Dicter' }).click();
    await expect(field).toHaveValue('un soleil qui sourit');
    await expect(form.getByLabel('Zone de dessin').locator('polyline')).toHaveCount(0);   // rien ne part de soi-même

    await form.getByRole('button', { name: 'Dessiner' }).click();
    const lines = form.getByLabel('Zone de dessin').locator('polyline');
    await expect(lines).toHaveCount(1);
    await expect(form.getByLabel('Légende (facultatif)')).toHaveValue('Bonne fête');
    const change = form.getByLabel('Décrire une retouche');
    await change.fill('Ajoute un trait');
    await change.press('Enter');
    await expect(lines).toHaveCount(2);
    await form.getByRole('button', { name: "Revenir au dessin d'avant" }).click();
    await expect(lines).toHaveCount(1);
    expect(await page.evaluate(() => document.documentElement.scrollWidth - innerWidth)).toBeLessThanOrEqual(0);
    if (process.env['SHOTS']) await form.screenshot({ path: `${process.env['SHOTS']}/dessin-${info.project.name}.png` });

    await form.getByRole('button', { name: 'Envoyer' }).click();
    await expect(page.getByRole('status').filter({ hasText: '1 trait · Bonne fête' })).toBeVisible({ timeout: 15_000 });

    // Le même micro dans l'assistant, sans redemander.
    await page.getByRole('button', { name: 'Assistant', exact: true }).click();
    const panel = page.getByRole('region', { name: 'Assistant' });
    await panel.getByRole('button', { name: "J'ai compris" }).click();
    await panel.getByRole('button', { name: 'Dicter' }).click();
    await expect(panel.getByText('Parlez, Kiwibi écrit…')).toBeVisible();
    if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/dictee-${info.project.name}.png` });
    await expect(panel.getByLabel('Votre question')).toHaveValue('un soleil qui sourit');
    await expect(panel.getByRole('button', { name: 'Dicter' })).toHaveAttribute('aria-pressed', 'false');
  } finally {
    unplug();
  }
});
