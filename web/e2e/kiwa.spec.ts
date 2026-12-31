import { expect, test } from '@playwright/test';
import { addKey, signUp } from './kiwibi';

test('Kiwa guide avec la page du wiki, et un message à son créateur ne part qu’avec le bouton', async ({ page }, info) => {
  await signUp(page);
  await addKey(page, 'sk-essai-valide-0123456789wxyz');
  await page.getByRole('button', { name: 'Assistant', exact: true }).click();
  const panel = page.getByRole('region', { name: 'Assistant' });
  await panel.getByRole('button', { name: "J'ai compris" }).click();
  const field = panel.getByLabel('Votre question');

  await field.fill('Comment faire pour ranger mes appareils ?');
  await field.press('Enter');
  await expect(panel.getByText('Ouvrez Appareils, puis Rangement.')).toBeVisible({ timeout: 15_000 });
  await expect(panel.getByRole('link', { name: 'Ranger ses appareils par pièce' }))
    .toHaveAttribute('href', 'https://github.com/Stan92/kiwibi/wiki/Pieces');

  // Le serveur des essais n'envoie pas d'e-mails, donc ne propose pas d'écrire : la fiche est servie ici telle qu'il la donne.
  const id = '0193f5c0-0000-7000-8000-000000000001';
  const sheet = {
    id, state: 'pending', rule: null, command: null, target: 'Stan Sainte-Rose', devices: [], same: null,
    message: { subject: 'Une idée', text: 'Bonjour,\n\nPensez-vous à une version marine ?', name: 'Camille', email: 'camille@example.com' },
  };
  await page.route('**/api/ai/questions', (route) => route.fulfill({
    contentType: 'application/x-ndjson',
    body: [{ type: 'text', text: 'Relisez, puis envoyez.' }, { type: 'done', conversation: id, title: 'Message', provider: 'anthropic', sources: [], proposals: [sheet], outputs: [] }]
      .map((line) => JSON.stringify(line) + '\n').join(''),
  }));
  let sent = 0;
  await page.route(`**/api/ai/proposals/${id}/send`, (route) => {
    sent++;
    return route.fulfill({ json: { ...sheet, state: 'accepted' } });
  });
  await field.fill('Écris à ton créateur.');
  await field.press('Enter');
  const card = panel.getByRole('group', { name: 'Message proposé : Une idée' });
  await expect(card).toContainText('Votre nom (Camille) et votre adresse (camille@example.com) seront joints au message');
  expect(await page.evaluate(() => document.documentElement.scrollWidth - innerWidth)).toBeLessThanOrEqual(0);
  if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/kiwa-message-${info.project.name}.png` });
  expect(sent).toBe(0);
  await card.getByRole('button', { name: 'Envoyer' }).click();
  await expect(card.getByRole('status')).toContainText('Message envoyé. La réponse arrivera à camille@example.com.');
  expect(sent).toBe(1);
});
