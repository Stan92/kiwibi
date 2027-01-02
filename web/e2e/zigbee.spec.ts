import { expect, test } from '@playwright/test';
import { addThing, signUp, startZigbee } from './kiwibi';

test('un Zigbee2MQTT fait entrer ses appareils, et ils se commandent', async ({ page }, info) => {
  test.slow();
  const shot = async (name: string) => {
    if (!process.env['SHOTS']) return;
    await page.waitForTimeout(300); // la fin des transitions
    await page.screenshot({ path: `${process.env['SHOTS']}/zigbee-${name}-${info.project.name}.png` });
  };
  const user = await signUp(page);
  const place = await user.addPlace('Maison');
  await user.addRoom('Salon', place.id);
  await page.goto('/devices');
  await page.getByRole('button', { name: 'Ajouter', exact: true }).click();
  await expect(page.getByRole('dialog', { name: 'Que voulez-vous ajouter ?' })).toHaveCSS('opacity', '1');
  await shot('choix');
  await page.getByRole('dialog').getByRole('button', { name: 'Fermer' }).click();
  await expect(page.getByRole('dialog')).toBeHidden();

  await addThing(page, 'Zigbee2MQTT');
  const link = page.getByRole('dialog', { name: 'Relier Zigbee2MQTT' });
  await link.getByLabel('Son nom').fill('Zigbee du bas');
  await link.getByRole('button', { name: 'Continuer' }).click();
  const dialog = page.getByRole('dialog', { name: 'Zigbee du bas' });
  // Laissé là, puis repris : il n'y en a toujours qu'un, et « Rangement » dit qu'il ne s'est jamais connecté.
  await dialog.getByRole('button', { name: 'Plus tard' }).click();
  await expect(dialog).toBeHidden();
  await page.goto('/devices?tab=rooms');
  const idle = page.getByRole('region', { name: 'Ranger mes appareils' }).getByRole('listitem').filter({ hasText: 'Zigbee du bas' });
  await expect(idle).toHaveCount(1);
  await expect(idle).toContainText('Jamais connecté');
  await page.goto('/devices');
  await addThing(page, 'Zigbee2MQTT');
  await expect(link).toContainText('« Zigbee du bas » est déjà dans Kiwibi');
  await shot('reprendre');
  await link.getByRole('button', { name: 'Le relier' }).click();
  const settings = await dialog.getByLabel('À recopier').inputValue();
  expect(settings).toContain('server: mqtts://capteurs.example:8884');
  await expect(dialog.getByRole('status')).toContainText('En attente de Zigbee2MQTT');
  await shot('reglages');
  await dialog.getByRole('button', { name: 'Avec Home Assistant' }).click();
  await expect(dialog.getByLabel('À recopier')).toHaveValue(/^connection kiwibi\naddress capteurs\.example:8884\n/);
  await expect(dialog.getByRole('button', { name: 'Avec Home Assistant' })).toHaveAttribute('aria-pressed', 'true');
  await shot('home-assistant');
  await dialog.getByRole('button', { name: 'Zigbee2MQTT seul' }).click();
  await expect(dialog.getByLabel('À recopier')).toHaveValue(settings);

  const stop = startZigbee(settings.match(/user: (.+)/)![1], settings.match(/password: (.+)/)![1]);
  try {
    // Relié, la suite s'ouvre toute seule.
    const lamp = dialog.getByRole('listitem').filter({ hasText: 'Lampe du salon' });
    await expect(lamp).toBeVisible({ timeout: 30_000 });
    await expect(lamp.getByRole('checkbox')).toBeChecked();
    await expect(lamp.getByLabel('Pièce de Lampe du salon').locator('option:checked')).toHaveText('Salon');
    const lock = dialog.getByRole('listitem').filter({ hasText: 'Serrure' });
    await expect(lock).toContainText('Kiwibi ne commande ni les serrures ni les alarmes.');
    await expect(lock.getByRole('checkbox')).toHaveCount(0);
    await shot('liste');
    const kept = ['Lampe du salon', 'Serre', 'porte/entree'];
    for (const row of await dialog.getByRole('listitem').filter({ has: page.getByRole('checkbox') }).all())
      if (!kept.includes(await row.locator('strong').innerText())) await row.getByRole('checkbox').uncheck();
    await dialog.getByRole('button', { name: 'Ajouter 3 appareils' }).click();
    await expect(dialog).toBeHidden();

    const list = page.getByRole('region', { name: 'Liste des appareils' });
    await expect(list.getByRole('link', { name: 'Serre', exact: true })).toBeVisible();
    // Ceux que l'on a laissés de côté ont été vus : rien à annoncer.
    await expect(page.getByText('nouveaux appareils dans')).toBeHidden();
    await expect(list.getByText('1 objet')).toHaveCount(0);
    await shot('appareils');

    await list.getByRole('link', { name: 'Lampe du salon', exact: true }).first().click();
    await expect(page.getByRole('region', { name: 'Appareil', exact: true })).toContainText('En ligne', { timeout: 15_000 });
    await expect(page.getByText('Relié par')).toBeVisible();
    await expect(page.getByRole('tab', { name: 'États' })).toHaveCount(0);
    const power = page.getByRole('switch').first();
    await expect(power).not.toBeChecked();
    await power.click();
    // L'ampoule a répondu : ce n'est plus seulement ce qu'on lui a demandé.
    await expect(page.getByText('Lampe du salon · Allumée : Activé')).toBeVisible({ timeout: 15_000 });
    await expect(page.getByText('à confirmer')).toHaveCount(0);
    await expect(power).toBeChecked();
    await shot('ampoule');

    await page.getByRole('link', { name: 'Zigbee du bas' }).click();
    const things = page.getByRole('region', { name: 'Ses appareils' });
    await expect(things.getByRole('listitem')).toHaveCount(3);
    await expect(things.getByRole('button', { name: /^Ajouter \d+ appareils$/ })).toBeVisible();
    await shot('maison');

    // L'antenne est là : depuis le catalogue, il ne reste qu'à présenter l'appareil.
    const home = page.url();
    await page.goto('/help?q=nous p3z');
    await page.getByRole('button', { name: /Nous P3Z/ }).click();
    await expect(page.getByText("Vous avez déjà tout ce qu'il faut.")).toBeVisible();
    await page.getByRole('button', { name: "L'ajouter" }).click();
    const pairing = page.getByRole('dialog', { name: 'Mettez-le en appairage' });
    await expect(pairing.getByRole('status')).toContainText('à ajouter.');
    await shot('appairage');
    await pairing.getByRole('button', { name: 'Choisir' }).click();
    await expect(page.getByRole('dialog', { name: 'Zigbee du bas' })).toBeVisible();
    await page.goto(home);
    await expect(things.getByRole('listitem')).toHaveCount(3);
  } finally {
    stop();
  }
  // Coupé, il le dit, et ses appareils aussi.
  await expect(page.getByRole('status').filter({ hasText: 'Zigbee du bas ne répond plus' })).toBeVisible({ timeout: 30_000 });
  await page.getByRole('region', { name: 'Ses appareils' }).getByRole('link', { name: 'Serre' }).click();
  // Eux, au passage suivant du serveur : 30 secondes au plus.
  await expect(page.getByRole('status').filter({ hasText: 'Zigbee du bas ne répond plus' })).toBeVisible({ timeout: 45_000 });
  await shot('coupure');
});
