import { expect, test } from '@playwright/test';
import { adminUrl } from '../playwright.config';

const shots = process.env['SHOTS'];
const day = (n: number) => new Date(Date.now() - n * 86_400_000).toISOString();

/** Trois services sur 90 jours, dont une panne en cours, une ancienne, et des jours d'avant la mise en service. */
const broken = {
  at: new Date().toISOString(), level: 'down',
  services: (['site', 'cards', 'mails'] as const).map((service) => ({
    service, level: service === 'cards' ? 'down' : 'good', uptime: service === 'cards' ? 99.62 : 100,
    days: Array.from({ length: 90 }, (_, i) => {
      const bad = service === 'cards' && (i === 89 || i === 70);
      return { day: day(89 - i).slice(0, 10), level: i < 20 ? null : bad ? (i === 89 ? 'down' : 'disturbed') : 'good', uptime: i < 20 ? null : bad ? 91.4 : 100 };
    }),
  })),
  notices: [
    { kind: 'incident', state: 'current', text: 'Les appareils ne se connectent plus. Nous cherchons la cause.', startsAt: day(0.02), endsAt: day(-0.2) },
    { kind: 'maintenance', state: 'coming', text: 'Mise à jour de la base : Kiwibi sera coupé quelques minutes.', startsAt: day(-2), endsAt: day(-2.1) },
    { kind: 'maintenance', state: 'ended', text: 'Changement de serveur.', startsAt: day(12), endsAt: day(11.9) },
  ],
};

test("la page d'état dit à tous, sans connexion, si Kiwibi marche", async ({ page }, info) => {
  // Depuis la page de connexion de Kiwibi, même quand le serveur ne répond plus.
  await page.goto('/login');
  const link = page.getByRole('link', { name: 'Kiwibi fonctionne-t-il ? État du service' });
  await expect(link).toHaveAttribute('href', `${adminUrl}/status/`);
  await page.route('**/api/auth/options', (route) => route.abort());
  await page.reload();
  await expect(link).toBeVisible();
  if (shots) await page.screenshot({ path: `${shots}/etat-lien-${info.project.name}.png` });

  // La vraie page, avec ses vraies vérifications.
  await page.goto(`${adminUrl}/status/`);
  await expect(page.getByRole('heading', { name: 'État de Kiwibi' })).toBeVisible();
  await expect(page.getByRole('status')).toContainText(/Tous les services fonctionnent|Vérification en cours/);

  // Une panne, donnée par un faux serveur.
  await page.route('**/status/now', (route) => route.fulfill({ json: broken }));
  await page.reload();
  await expect(page.getByRole('status')).toContainText('Un service est en panne');
  await expect(page.getByText('Incident · En cours')).toBeVisible();
  const cards = page.getByRole('article').filter({ hasText: 'Liaison des appareils' });
  await expect(cards).toContainText('En panne');
  await cards.getByRole('img').locator('span').last().click();
  await expect(cards).toContainText('91,4 %');
  await expect(page.getByText('Maintenance · Terminé')).toBeVisible();
  // Rien ne déborde, même sur un petit téléphone.
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth)).toBe(true);
  if (shots) await page.screenshot({ path: `${shots}/etat-panne-${info.project.name}.png`, fullPage: true });

  // En anglais, et le choix reste.
  await page.getByRole('button', { name: 'English' }).click();
  await expect(page.getByRole('status')).toContainText('A service is down');
  await page.reload();
  await expect(page.getByRole('heading', { name: 'Kiwibi status' })).toBeVisible();
  await page.emulateMedia({ colorScheme: 'dark' });
  if (shots) await page.screenshot({ path: `${shots}/etat-sombre-${info.project.name}.png`, fullPage: true });

  // L'administration elle-même est arrêtée : la page ouverte ne prétend pas que tout va bien.
  await page.route('**/status/now', (route) => route.abort());
  await page.reload();
  await expect(page.getByRole('status')).toContainText('The status of Kiwibi cannot be read');
});
