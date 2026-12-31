import { expect, test } from '@playwright/test';
import { signUp } from './kiwibi';

test.describe('application installable', () => {
  // Ici seulement, le programme de fond est laissé en marche : c'est lui qu'on regarde.
  test.use({ serviceWorkers: 'allow' });

  test("Kiwibi s'annonce comme une application et se garde pour s'ouvrir sans attendre", async ({ page }, info) => {
    const manifest = await (await page.request.get('/manifest.webmanifest')).json();
    expect(manifest).toMatchObject({ name: 'Kiwibi', display: 'standalone', start_url: '/' });
    for (const icon of manifest.icons) expect((await page.request.get(`/${icon.src}`)).status()).toBe(200);
    // Les raccourcis de l'icône mènent à des pages qui existent.
    expect(manifest.shortcuts.map((s: { url: string }) => s.url)).toEqual(['/dashboard#favoris', '/devices', '/alerts', '/automations']);

    await signUp(page);
    await page.goto('/dashboard');
    await expect(page.locator('link[rel="manifest"]')).toHaveAttribute('href', 'manifest.webmanifest');
    // Le programme de fond s'installe et prend la page en charge, sans rien casser sous les consignes de sécurité.
    await expect
      .poll(() => page.evaluate(async () => (await navigator.serviceWorker.getRegistration())?.active?.state), { timeout: 45_000 })
      .toBe('activated');

    await page.goto('/account?tab=notifications');
    const card = page.getByRole('region', { name: 'Cet appareil' });
    await expect(card.getByRole('heading', { name: 'Application' })).toBeVisible();
    await expect(card.getByRole('heading', { name: 'Notifications' })).toBeVisible();
    // Un navigateur sans écran refuse d'office les notifications : la carte le dit, et ne propose pas ce qui échouerait.
    await expect(card).toContainText('Les notifications de Kiwibi sont bloquées sur cet appareil.');
    await expect(card.getByRole('button', { name: 'Activer les notifications' })).toBeHidden();
    if (process.env['SHOTS']) await card.screenshot({ path: `${process.env['SHOTS']}/cet-appareil-${info.project.name}.png` });

    // Une page de l'application rechargée vient maintenant du programme de fond, et marche toujours.
    await page.reload();
    await expect(page.getByRole('region', { name: 'Cet appareil' })).toBeVisible();
  });
});
