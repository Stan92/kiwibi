import { expect, test } from '@playwright/test';
import { signUp } from './kiwibi';

// Un petit écran d'ordinateur portable, et un téléphone : la fenêtre d'un appareil y est plus haute que la place.
for (const viewport of [{ width: 1100, height: 520 }, { width: 360, height: 560 }]) {
  test(`une fenêtre garde ses boutons visibles à ${viewport.width} × ${viewport.height}`, async ({ page }) => {
    await page.setViewportSize(viewport);
    const account = await signUp(page);
    await account.addPlace('Maison');
    await page.goto('/devices');
    await page.getByRole('button', { name: 'Ajouter', exact: true }).click();

    const dialog = page.getByRole('dialog');
    await expect(dialog.getByText('Touchez la carte pour placer un point.')).toBeAttached();
    const add = dialog.getByRole('button', { name: 'Ajouter', exact: true });
    await expect(add).toBeInViewport({ ratio: 1 });
    await expect(dialog.getByRole('button', { name: 'Fermer' })).toBeInViewport({ ratio: 1 });
    // Le reste s'atteint en faisant défiler le contenu, sous les boutons qui ne bougent pas.
    await dialog.getByRole('button', { name: 'Ma position' }).scrollIntoViewIfNeeded();
    await expect(dialog.getByRole('button', { name: 'Ma position' })).toBeInViewport({ ratio: 1 });
    await expect(add).toBeInViewport({ ratio: 1 });
    expect(await dialog.locator('.modal-body').evaluate((e) => e.scrollWidth - e.clientWidth)).toBe(0);

    await dialog.getByLabel('Nom').fill('Sonde');
    await add.click();
    await expect(page.getByRole('heading', { name: "Clé de l'appareil" })).toBeVisible();
  });
}
