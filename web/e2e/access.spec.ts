import { expect, test } from '@playwright/test';
import { goTo, logIn, newEmail, openMenu, password, signUp, twoFactorCode } from './kiwibi';

test('une personne invitée choisit son mot de passe et ne voit que ses lieux', async ({ page, browser, baseURL }) => {
  const account = await signUp(page);
  await account.addPlace('Maison');
  await account.addPlace('Bureau');

  await page.goto('/users');
  await page.getByRole('button', { name: 'Ajouter' }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Nom').fill('Camille Martin');
  await dialog.getByLabel('Adresse e-mail').fill(newEmail());
  await dialog.getByLabel('Bureau').check();
  await dialog.getByRole('button', { name: 'Ajouter' }).click();
  // Sans Mailjet, la page ne prétend pas avoir envoyé l'invitation.
  await expect(dialog).toContainText('Envoyez ce lien à la personne invitée');
  const link = await dialog.getByLabel('Lien', { exact: true }).inputValue();

  const context = await browser.newContext({ baseURL });
  const guest = await context.newPage();
  await guest.goto(link);
  await expect(guest.getByRole('heading', { name: 'Bienvenue, Camille Martin' })).toBeVisible();
  const enter = guest.getByRole('button', { name: 'Entrer dans Kiwibi' });
  await guest.getByLabel('Choisissez un mot de passe').fill('motdepasse');
  await enter.click();
  await expect(guest.getByRole('alert')).toContainText('une majuscule, un chiffre, un caractère spécial');
  await guest.getByLabel('Choisissez un mot de passe').fill(password);
  await guest.getByLabel('Confirmation').fill(password + '!');
  await enter.click();
  await expect(guest.getByRole('alert')).toContainText('différents');
  await guest.getByLabel('Confirmation').fill(password);
  await enter.click();
  await expect(guest).toHaveURL('/dashboard');
  await guest.goto('/places');
  const places = guest.getByRole('region', { name: 'Liste des lieux' }).getByRole('listitem');
  await expect(places).toContainText('Bureau');
  await expect(places).toHaveCount(1);
  await expect(guest.getByRole('button', { name: 'Ajouter un lieu' })).toBeHidden();
  await guest.goto('/users');
  await expect(guest).toHaveURL('/dashboard');

  // Le lien ne sert qu'une fois.
  await guest.goto('about:blank');
  await guest.goto(link);
  await expect(guest.getByRole('alert')).toContainText('déjà servi');
  await context.close();
});

test('la connexion ramène à la page demandée, et la session survit au rechargement', async ({ page }) => {
  const { email } = await signUp(page);
  await page.context().clearCookies();
  await page.goto('/places');
  await expect(page.getByRole('heading', { name: 'Connexion' })).toBeVisible();
  await expect(page.getByText('Mot de passe oublié ?')).toBeHidden(); // les e-mails ne sont pas réglés ici

  await logIn(page, email, 'pas-le-bon-mot-de-passe');
  await expect(page.getByRole('alert')).toContainText('incorrect');
  await logIn(page, email);
  await expect(page).toHaveURL('/places');
  await page.reload();
  await expect(page.getByRole('heading', { name: 'Lieux et carte' })).toBeVisible();

  await page.getByRole('button', { name: 'Mon profil' }).click();
  await page.getByRole('button', { name: 'Se déconnecter' }).click();
  await expect(page).toHaveURL('/login');
  await page.goto('/places');
  await expect(page).toHaveURL(/\/login/);
});

test('la double authentification demande un second code', async ({ page }) => {
  const { email } = await signUp(page);
  await page.goto('/account');
  await page.getByRole('button', { name: 'Activer' }).click();
  const dialog = page.getByRole('dialog');
  const key = await dialog.getByLabel('Ou recopiez cette clé').inputValue();
  await dialog.getByLabel(/Code à six chiffres/).fill(twoFactorCode(key));
  await dialog.getByLabel(/Votre mot de passe/).fill(password);
  await dialog.getByRole('button', { name: 'Activer' }).click();
  await expect(page.getByText('Activée', { exact: true })).toBeVisible();

  await page.context().clearCookies();
  await page.goto('/login');
  await logIn(page, email);
  const code = page.getByLabel(/Code de votre application/);
  await code.fill('000000');
  await page.getByRole('button', { name: 'Valider' }).click();
  await expect(page.getByRole('alert')).toContainText("n'est pas le bon");
  await code.fill(twoFactorCode(key));
  await page.getByRole('button', { name: 'Valider' }).click();
  await expect(page).toHaveURL('/dashboard');
});

test("aucune page ne déborde de l'écran ni n'écrit d'erreur", async ({ page }) => {
  const account = await signUp(page);
  const place = await account.addPlace('Un lieu au nom vraiment long, pour voir', { latitude: 48.85, longitude: 2.35 });
  const { deviceId } = await account.addDevice('Un appareil au nom vraiment long, lui aussi', place.id);
  const errors: string[] = [];
  page.on('console', (message) => message.type() === 'error' && errors.push(message.text()));
  page.on('pageerror', (error) => errors.push(error.message));

  await page.goto('/dashboard');
  for (const name of ['Appareils', 'Lieux et carte', 'Alertes', 'Utilisateurs', 'Connexions', 'Accueil']) {
    await goTo(page, name);
    await expect(page.getByRole('heading', { level: 1, name })).toBeVisible();
    expect(await overflow(), name).toBe(0);
  }
  for (const path of [`/devices/${deviceId}`, '/problems', '/account']) {
    await page.goto(path);
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
    await page.waitForLoadState('networkidle');
    expect(await overflow(), path).toBe(0);
  }
  expect(errors).toEqual([]);

  function overflow() {
    return page.evaluate(() => Math.max(0, document.documentElement.scrollWidth - document.documentElement.clientWidth));
  }
});

test('choisir sa photo de profil, puis la supprimer', async ({ page }) => {
  await signUp(page);
  await page.goto('/dashboard');
  await openMenu(page);
  const face = page.getByRole('button', { name: 'Votre photo' });
  const dialog = page.getByRole('dialog', { name: 'Votre photo' });
  const choose = async (file: { name: string; mimeType: string; buffer: Buffer }) =>
    dialog.getByLabel('Fichier de la photo').setInputFiles(file);

  await expect(face).toContainText('DD');
  await face.click();
  await choose({ name: 'notes.png', mimeType: 'image/png', buffer: Buffer.from('pas une image') });
  await expect(dialog.getByRole('alert')).toContainText('ne peut pas être lue');
  await choose({ name: 'moi.png', mimeType: 'image/png', buffer: await page.screenshot() });
  await expect(dialog).toBeHidden();
  const picture = face.locator('img');
  await expect.poll(() => picture.evaluate((image: HTMLImageElement) => [image.naturalWidth, image.naturalHeight])).toEqual([256, 256]);

  // Elle est aussi dans la liste des utilisateurs.
  await page.goto('/users');
  await expect(page.getByRole('row').filter({ hasText: 'Dominique Durand' }).locator('img')).toBeVisible();

  await openMenu(page);
  await expect(picture).toBeVisible();
  await face.click();
  await dialog.getByRole('button', { name: 'Supprimer' }).click();
  await expect(dialog).toBeHidden();
  await expect(picture).toBeHidden();
  await expect(face).toContainText('DD');
});
