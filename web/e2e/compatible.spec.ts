import { Page, expect, test } from '@playwright/test';
import { signUp } from './kiwibi';

const shots = (page: Page, project: string) => async (name: string) => {
  if (!process.env['SHOTS']) return;
  await page.waitForTimeout(300); // la fin des transitions
  await page.screenshot({ path: `${process.env['SHOTS']}/catalogue-${name}-${project}.png`, fullPage: true });
};

test("l'aide dit si un appareil marche, et mène à son guide", async ({ page }, info) => {
  const shot = shots(page, info.project.name);
  const user = await signUp(page);
  await user.addPlace('Maison');
  await page.goto('/help');
  const search = page.getByRole('searchbox', { name: 'Rechercher' });
  await search.fill('ikea');
  await expect(page.getByRole('button', { name: /IKEA/ })).toHaveCount(20);
  await shot('ikea');
  await search.fill('E2206');
  await page.getByRole('button', { name: /IKEA E2206.*Avec un petit ordinateur/ }).click();
  await expect(page.getByRole('heading', { name: 'IKEA E2206', level: 1 })).toBeVisible();
  await expect(page.getByText('Allumer et éteindre')).toBeVisible();
  await expect(page.getByText('Une antenne Zigbee USB')).toBeVisible();
  await shot('fiche');
  await page.getByRole('link', { name: 'Ouvrir le guide' }).click();
  await expect(page).toHaveURL(/\/help\/zigbee$/);

  // « Ne marche pas » dit pourquoi, et par quoi le remplacer.
  await page.goto('/help?q=lave-linge bosch');
  await page.getByRole('button', { name: /^Bosch.*Ne marche pas/ }).click();
  await expect(page.getByText("Kiwibi ne s'y relie pas encore.")).toBeVisible();
  await expect(page.getByRole('link', { name: 'Ouvrir le guide' })).toBeHidden();
  await shot('non');
  await page.getByRole('link', { name: /Shelly Plug S Gen3/ }).click();
  await expect(page.getByRole('heading', { name: 'Shelly Plug S Gen3', level: 1 })).toBeVisible();
});

test("« Ajouter » commence par chercher l'appareil, connu ou non", async ({ page }, info) => {
  const shot = shots(page, info.project.name);
  const user = await signUp(page);
  await user.addPlace('Maison');
  await page.goto('/devices');
  const choose = page.getByRole('dialog', { name: 'Que voulez-vous ajouter ?' });
  const sensor = page.getByRole('dialog', { name: 'Ajouter un capteur du commerce' });

  await page.getByRole('button', { name: 'Ajouter', exact: true }).click();
  await choose.getByRole('searchbox').fill('plug s gen3');
  await expect(choose.getByRole('button', { name: /Shelly Plug S Gen3.*Devrait marcher/ })).toBeVisible();
  await shot('ajouter');
  await choose.getByRole('button', { name: /Shelly Plug S Gen3/ }).click();
  await expect(sensor.getByLabel('Son nom')).toHaveValue('Shelly Plug S Gen3');
  await sensor.getByRole('button', { name: 'Annuler' }).click();
  await expect(sensor).toBeHidden();

  // Sans antenne reliée, une ampoule Zigbee passe par sa fiche : elle dit quoi acheter.
  await page.getByRole('button', { name: 'Ajouter', exact: true }).click();
  await choose.getByRole('searchbox').fill('nous p3z');
  await choose.getByRole('button', { name: /Nous P3Z/ }).click();
  await expect(page.getByRole('heading', { name: 'Nous P3Z', level: 1 })).toBeVisible();

  await page.goto('/devices');
  await page.getByRole('button', { name: 'Ajouter', exact: true }).click();
  await choose.getByRole('searchbox').fill('trucmuche 42');
  await expect(choose.getByRole('heading', { name: 'Nous ne connaissons pas cet appareil' })).toBeVisible();
  await choose.getByRole('button', { name: /je ne sais pas/ }).click();
  await expect(choose.getByText('cherchez « MQTT »')).toBeVisible();
  await shot('inconnu');
  await choose.getByRole('button', { name: /^MQTT, Shelly ou Tasmota/ }).click();
  await expect(sensor.getByLabel('Son nom')).toHaveValue('');
});
