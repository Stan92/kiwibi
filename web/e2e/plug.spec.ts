import { expect, test } from '@playwright/test';
import { addThing, choose, openTab, signUp, startPlug } from './kiwibi';

test('une prise du commerce se commande une fois que c’est permis', async ({ page }, info) => {
  test.slow();
  page.setDefaultTimeout(15_000); // un libellé changé se voit tout de suite
  const shot = async (name: string) => {
    if (!process.env['SHOTS']) return;
    await page.waitForTimeout(300); // la fin des transitions
    await page.screenshot({ path: `${process.env['SHOTS']}/prise-${name}-${info.project.name}.png` });
  };
  const user = await signUp(page);
  await user.addPlace('Maison');
  await page.goto('/devices');
  await addThing(page, 'Un capteur du commerce');
  const add = page.getByRole('dialog', { name: 'Ajouter un capteur du commerce' });
  await add.getByLabel('Son nom').fill('Prise du bureau');
  await add.getByRole('button', { name: 'Ajouter', exact: true }).click();
  const access = page.getByRole('dialog', { name: 'Prise du bureau' });
  const stop = startPlug(await access.getByLabel("Nom d'utilisateur").inputValue(), await access.getByLabel('Mot de passe').inputValue());
  try {
    await expect(access.getByRole('status')).toContainText('Premier message reçu', { timeout: 20_000 });
    await access.getByRole('button', { name: 'Fermer' }).click();
    await expect(access).toBeHidden();
    await page.getByRole('button', { name: 'Qualifier Prise du bureau' }).click();
    const qualify = page.getByRole('dialog', { name: 'Qualifier Prise du bureau' });
    await qualify.getByRole('button', { name: "C'est bon" }).click();
    await expect(page.getByRole('heading', { name: 'Prise du bureau' })).toBeVisible();

    // D'abord, elle ne fait que dire son état.
    await openTab(page, 'États');
    await expect(page.getByRole('switch')).toHaveCount(0);
    await shot('avant');
    await page.getByRole('button', { name: 'Permettre de commander' }).click();
    const sure = page.getByRole('dialog', { name: 'Commander depuis Kiwibi' });
    await expect(sure).toContainText('congélateur');
    await shot('permettre');
    await sure.getByRole('button', { name: 'Permettre' }).click();
    await expect(sure).toBeHidden();

    await openTab(page, 'Commandes');
    const on = page.getByRole('switch', { name: /En marche/ });
    await expect(on).not.toBeChecked();
    await page.waitForTimeout(1500); // la prise se reconnecte
    await on.click();
    await expect(page.getByText(/Prise · En marche\s: Activé/)).toBeVisible({ timeout: 15_000 });
    await expect(on).toBeChecked();
    await shot('allumee');

    await choose(page.getByRole('region', { name: 'Appareil', exact: true }), 'Ne plus commander');
    await page.getByRole('dialog').getByRole('button', { name: 'Ne plus commander' }).click();
    await openTab(page, 'États');
    await expect(page.getByRole('switch')).toHaveCount(0);
  } finally {
    stop();
  }
});
