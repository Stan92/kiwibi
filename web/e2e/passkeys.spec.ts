import { expect, test } from '@playwright/test';
import { logIn, password, signUp, virtualAuthenticator } from './kiwibi';

// Ici, la proposition « Se connecter plus vite ? » n'a encore jamais été faite.
test.use({ storageState: { cookies: [], origins: [] } });

test('ajouter une clé d\'accès, puis se connecter avec elle', async ({ page, context, browserName }) => {
  test.skip(browserName !== 'chromium', 'authentificateur simulé par Chromium seulement');
  await virtualAuthenticator(await context.newCDPSession(page));
  await signUp(page);

  await page.goto('/account');
  const card = page.getByRole('region', { name: "Clés d'accès" });
  await card.getByRole('button', { name: "Ajouter une clé d'accès" }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Votre mot de passe Kiwibi').fill(password);
  await dialog.getByRole('button', { name: 'Continuer' }).click();
  await dialog.getByLabel('Nom de la clé').fill('Téléphone de test');
  await dialog.getByRole('button', { name: 'Créer la clé' }).click();
  await expect(dialog).toBeHidden();
  await expect(card.getByText('Téléphone de test')).toBeVisible();
  await expect(card.getByText(/jamais utilisée/)).toBeVisible();

  const signOut = async () => {
    await page.evaluate(() => localStorage.clear());
    await context.clearCookies();
  };
  // Déconnecté, la clé suffit : le navigateur la propose de lui-même dans le champ e-mail (l'authentificateur simulé accepte aussitôt).
  await signOut();
  await page.goto('/login');
  await page.getByRole('button', { name: 'Mon profil' }).waitFor();

  // Un navigateur sans cette proposition : le bouton.
  await signOut();
  await page.addInitScript(() => { PublicKeyCredential.isConditionalMediationAvailable = async () => false; });
  await page.goto('/login');
  await page.getByRole('button', { name: "Se connecter avec une clé d'accès" }).click();
  await page.getByRole('button', { name: 'Mon profil' }).waitFor();

  await page.goto('/sign-ins');
  await expect(page.getByRole('region', { name: 'Journal des connexions' }).getByRole('row').filter({ hasText: "Réussie, par clé d'accès" })).toHaveCount(2);

  // Supprimée, elle ne connecte plus.
  await page.goto('/account');
  await card.getByRole('button', { name: 'Supprimer Téléphone de test' }).click();
  await dialog.getByLabel('Votre mot de passe Kiwibi').fill(password);
  await dialog.getByRole('button', { name: 'Supprimer' }).click();
  await expect(dialog).toBeHidden();
  await expect(card.getByText('Téléphone de test')).toBeHidden();
});

test('sur téléphone, une clé est proposée une fois après le mot de passe', async ({ page, context, browserName }, info) => {
  test.skip(browserName !== 'chromium' || info.project.name !== 'mobile', 'téléphone simulé par Chromium seulement');
  await virtualAuthenticator(await context.newCDPSession(page));
  const account = await signUp(page);
  await context.clearCookies();
  // Pas de proposition discrète : la connexion passe par le mot de passe.
  await page.addInitScript(() => { PublicKeyCredential.isConditionalMediationAvailable = async () => false; });
  await page.goto('/login');
  await logIn(page, account.email);
  await expect(page.getByRole('heading', { name: 'Se connecter plus vite ?' })).toBeVisible();
  await page.getByRole('button', { name: "Créer une clé d'accès" }).click();
  await page.getByRole('button', { name: 'Mon profil' }).waitFor();
  await page.goto('/account');
  await expect(page.getByRole('region', { name: "Clés d'accès" }).getByText('Android')).toBeVisible();

  // Une seule fois par appareil.
  await context.clearCookies();
  await page.goto('/login');
  await logIn(page, account.email);
  await page.getByRole('button', { name: 'Mon profil' }).waitFor();
});
