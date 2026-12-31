import { execFileSync } from 'node:child_process';
import { expect, test } from '@playwright/test';
import { openMenu, signUp } from './kiwibi';

/** Le compte de cette adresse devient un espace du bac à sable, ou le compte des démonstrations. */
function becomes(email: string, kind: 'sandbox' | 'demo' | 'customer'): void {
  execFileSync('docker', ['exec', 'kiwibi-postgres', 'psql', '-U', 'kiwibi', '-d', 'kiwibi_e2e', '-c', `
    UPDATE "Accounts" a SET "Kind" = '${kind}', "ExpiresAt" = ${kind === 'sandbox' ? "now() + interval '24 hours'" : 'NULL'}
    FROM "Memberships" m JOIN "AspNetUsers" u ON u."Id" = m."UserId"
    WHERE m."AccountId" = a."Id" AND u."Email" = '${email}'`]);
}

// Un espace oublié occuperait une place du bac à sable des parcours, où elles sont comptées.
let trial: string | null = null;
test.afterEach(() => {
  if (trial) becomes(trial, 'customer');
  trial = null;
});

test("un espace d'essai l'annonce, dit quand il sera effacé et ne propose pas ce qui en sortirait", async ({ page }) => {
  const user = await signUp(page);
  becomes(trial = user.email, 'sandbox');
  await page.goto('/');
  const banner = page.getByRole('status').filter({ hasText: "Espace d'essai" });
  await expect(banner).toContainText('Il sera effacé le');
  // Effacer demande seulement une confirmation : le visiteur n'a pas de mot de passe.
  await banner.getByRole('button', { name: 'Effacer maintenant' }).click();
  const dialog = page.getByRole('dialog');
  await expect(dialog).toContainText('Rien ne pourra être récupéré.');
  await expect(dialog.getByLabel('Mot de passe')).toHaveCount(0);
  await dialog.getByRole('button', { name: 'Annuler' }).click();
  await expect(dialog).toBeHidden();
  await page.goto('/account');
  await expect(page.getByRole('heading', { name: 'Mot de passe' })).toHaveCount(0);
  await expect(page.getByRole('heading', { name: 'Double authentification' })).toHaveCount(0);
  await expect(page.getByRole('tab', { name: 'Notifications' })).toHaveCount(0);
  await openMenu(page);
  await page.getByRole('navigation', { name: 'Menu principal' }).getByRole('button', { name: 'Gérer' }).click();
  await expect(page.getByRole('link', { name: 'Utilisateurs' })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Intégrations' })).toHaveCount(0);
  await expect(page.getByRole('link', { name: 'Écrans muraux' })).toHaveCount(0);
});

test('le compte de démonstration annonce sa remise à zéro', async ({ page }) => {
  const user = await signUp(page);
  becomes(user.email, 'demo');
  await page.goto('/');
  await expect(page.getByRole('status').filter({ hasText: 'Compte de démonstration' })).toContainText('Remis à zéro chaque nuit.');
});
