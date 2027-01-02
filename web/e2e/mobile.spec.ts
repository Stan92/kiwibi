import { expect, test } from '@playwright/test';
import { openRule, signUp } from './kiwibi';

test.describe('sur un petit téléphone', () => {
  test.use({ viewport: { width: 360, height: 700 } });

  test('aucune page ne déborde ni ne défile de côté', async ({ page }) => {
    const account = await signUp(page);
    const place = await account.addPlace('Résidence secondaire de la montagne');
    const device = await account.addDevice('Capteur de la cave à vin du sous-sol', place.id);
    await account.addDevice('Salon', place.id);
    // Une règle au nom long, créée par l'écran : son tableau était le plus à l'étroit.
    await openRule(page);
    const dialog = page.getByRole('dialog');
    await dialog.getByLabel('Nom').fill('Température trop haute dans la cave à vin');
    await dialog.getByRole('button', { name: 'Ajouter' }).click();
    await expect(dialog).toBeHidden();

    await expect(page.locator('meta[name="viewport"]')).toHaveAttribute('content', /maximum-scale=1, user-scalable=no/);
    for (const path of ['dashboard', 'devices', `devices/${device.deviceId}`, 'map', 'places', 'alerts', 'create', 'create/silent', 'users', 'sign-ins', 'account', 'problems', 'help', 'help?q=ikea', `help/device?id=${encodeURIComponent('zigbee|IKEA|E2206')}`, 'help/zigbee?way=none', 'help/zigbee?way=none&step=4', 'help/zigbee?way=assistant&step=1']) {
      await page.goto(`/${path}`);
      await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
      await page.waitForLoadState('networkidle');
      const wide = await page.evaluate(() => ({
        page: document.documentElement.scrollWidth - document.documentElement.clientWidth,
        // La barre du haut : la page coupe ce qui dépasse, la photo de profil disparaissait sans faire défiler.
        bar: document.querySelector<HTMLElement>('.kb-bar')!.scrollWidth - document.querySelector<HTMLElement>('.kb-bar')!.clientWidth,
        // Ce qui défilerait de côté à l'intérieur de la page : un tableau trop large, par exemple. Une barre d'onglets
        // défile exprès : l'onglet ouvert y reste en vue.
        inside: [...document.querySelectorAll<HTMLElement>('main *:not(.kb-tabs)')]
          .filter((e) => e.scrollWidth > e.clientWidth + 1 && ['auto', 'scroll'].includes(getComputedStyle(e).overflowX))
          .map((e) => `${e.tagName.toLowerCase()}.${e.className}`),
        // Ce que la page coupe à droite, sans défiler : un texte qui ne revient pas à la ligne.
        cut: [...document.querySelectorAll<HTMLElement>('main *')]
          .filter((e) => !e.closest('.kb-tabs, .leaflet-container, .visually-hidden') && e.getBoundingClientRect().right > innerWidth + 1)
          .map((e) => `${e.tagName.toLowerCase()}.${e.className}`),
      }));
      expect(wide, path).toEqual({ page: 0, bar: 0, inside: [], cut: [] });
    }
  });

  test('en très grand et en contraste fort, rien ne déborde non plus', async ({ page }) => {
    const account = await signUp(page);
    const place = await account.addPlace('Résidence secondaire de la montagne');
    const device = await account.addDevice('Capteur de la cave à vin du sous-sol', place.id);
    await page.goto('/account');
    const display = page.getByRole('region', { name: 'Affichage' });
    await display.getByRole('button', { name: 'Très grande' }).click();
    await display.getByRole('button', { name: 'Fort' }).click();
    for (const path of ['account', 'dashboard', 'devices', `devices/${device.deviceId}`, 'map', 'places', 'alerts', 'automations', 'users', 'help', 'help/zigbee?way=none&step=2']) {
      await page.goto(`/${path}`);
      await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
      await page.waitForLoadState('networkidle');
      // Le choix est gardé d'une page à l'autre.
      expect(await page.evaluate(() => getComputedStyle(document.documentElement).fontSize)).toBe('20.8px');
      const wide = await page.evaluate(() => [document.documentElement, document.querySelector<HTMLElement>('.kb-bar')!].map((e) => e.scrollWidth - e.clientWidth));
      expect(wide, path).toEqual([0, 0]);
      if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/grand-${path.split('/')[0]}.png` });
    }
  });
});
