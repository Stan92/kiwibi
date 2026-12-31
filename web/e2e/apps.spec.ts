import { expect, test } from '@playwright/test';
import { password, signUp } from './kiwibi';

// L'exemple de la norme (RFC 7636) : le secret de l'application, et son empreinte.
const verifier = 'dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk';
const challenge = 'E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM';
const client = 'https://claude.ai/oauth/claude-code-client-metadata';
const back = 'http://localhost:3118/callback';
const demand = (url = back) => `/authorize?${new URLSearchParams({
  client_id: client, redirect_uri: url, response_type: 'code', code_challenge: challenge, code_challenge_method: 'S256', state: 'etat-1', scope: 'read',
})}`;

test('relier une application extérieure, la laisser lire, puis la retirer', async ({ page, request }, info) => {
  // À la place du programme qui attend la réponse sur l'ordinateur de la personne.
  await page.route((url) => url.href.startsWith(back), (route) => route.fulfill({ contentType: 'text/html; charset=utf-8', body: '<h1>Programme relié</h1>' }));
  const user = await signUp(page);
  const device = await user.addDevice('Thermomètre', (await user.addPlace('Salon')).id);

  // Fermé tant que le super administrateur ne l'a pas ouvert.
  await page.goto(demand());
  await expect(page.getByText('sont fermées pour ce compte')).toBeVisible();
  await page.getByRole('link', { name: 'Ouvrir mon compte' }).click();
  const card = page.getByRole('region', { name: 'Applications reliées' });
  await card.getByRole('button', { name: 'Ouvrir aux utilisateurs du compte' }).click();
  await expect(card.getByText('Aucune application')).toBeVisible();
  await expect(card.getByLabel('Adresse à donner à Claude')).toHaveValue(/\/mcp$/);

  // Refuser renvoie à l'application, sans rien lui donner.
  await page.goto(demand());
  await page.getByRole('button', { name: 'Refuser' }).click();
  await expect(page.getByText('Programme relié')).toBeVisible();
  expect(new URL(page.url()).searchParams.get('error')).toBe('access_denied');

  await page.goto(demand());
  await expect(page.getByRole('heading', { name: 'Relier Claude Code' })).toBeVisible();
  expect(await page.evaluate(() => document.documentElement.scrollWidth - innerWidth)).toBeLessThanOrEqual(0);
  if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/autoriser-${info.project.name}.png`, fullPage: true });
  await page.getByRole('button', { name: 'Autoriser' }).click();
  await expect(page.getByText('Programme relié')).toBeVisible();
  const answer = new URL(page.url()).searchParams;
  expect(answer.get('state')).toBe('etat-1');

  const tokens = await (await request.post('/oauth/token', {
    form: { grant_type: 'authorization_code', client_id: client, code: answer.get('code')!, redirect_uri: back, code_verifier: verifier },
  })).json();
  const read = () => request.post('/mcp', {
    headers: { Authorization: `Bearer ${tokens.access_token}`, Accept: 'application/json, text/event-stream' },
    data: { jsonrpc: '2.0', id: 1, method: 'tools/call', params: { name: 'list_devices', arguments: {} } },
  });
  expect(await (await read()).text()).toContain(device.deviceId);

  await page.goto('/account?tab=apps');
  await expect(card.getByText('Claude Code')).toBeVisible();
  if (process.env['SHOTS']) await card.screenshot({ path: `${process.env['SHOTS']}/reliees-${info.project.name}.png` });
  await card.getByRole('button', { name: 'Retirer Claude Code' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Retirer' }).click();
  await expect(card.getByText('Aucune application')).toBeVisible();
  expect((await read()).status()).toBe(401);
});

test('une demande inconnue ne renvoie nulle part, et il faut être connecté pour répondre', async ({ page }) => {
  const user = await signUp(page);
  await page.goto(demand('https://exemple.net/vol'));
  await expect(page.getByRole('alert')).toContainText("ne vient pas d'une application que Kiwibi connaît");
  await expect(page.getByRole('button', { name: 'Autoriser' })).toBeHidden();

  // Déconnecté, on passe par la connexion et on revient à la demande, entière.
  await page.context().clearCookies();
  await page.goto(demand());
  await page.getByLabel('Adresse e-mail').fill(user.email);
  await page.getByLabel('Mot de passe').fill(password);
  await page.getByRole('button', { name: 'Se connecter', exact: true }).click();
  await expect(page.getByRole('heading', { name: 'Relier Claude Code' })).toBeVisible();
});
