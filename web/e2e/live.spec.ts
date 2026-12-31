import { Page, expect, test } from '@playwright/test';
import { openJournal, openOrders, openTab, password, plugIn, signUp } from './kiwibi';

const shot = async (page: Page, name: string) => {
  if (!process.env['SHOTS']) return;
  await page.waitForTimeout(400);
  await page.screenshot({ path: `${process.env['SHOTS']}/${name}-${test.info().project.name}.png`, fullPage: true });
};

/** La réponse d'une caméra dessinée dans la page. */
function play(page: Page, offer: string): Promise<string> {
  return page.evaluate(async (sdp) => {
    const canvas = document.createElement('canvas');
    [canvas.width, canvas.height] = [640, 360];
    const ink = canvas.getContext('2d')!;
    setInterval(() => {
      ink.fillStyle = `hsl(${(Date.now() / 20) % 360} 60% 40%)`;
      ink.fillRect(0, 0, 640, 360);
    }, 50);
    const link = new RTCPeerConnection();
    await link.setRemoteDescription({ type: 'offer', sdp });
    link.addTrack(canvas.captureStream(20).getVideoTracks()[0]);
    await link.setLocalDescription(await link.createAnswer());
    await new Promise<void>((done) => {
      if (link.iceGatheringState === 'complete') return done();
      link.onicegatheringstatechange = () => link.iceGatheringState === 'complete' && done();
    });
    return link.localDescription!.sdp;
  }, offer);
}

/** Une caméra jouée par la page elle-même : la liaison vidéo est vraie, le serveur vidéo non. */
async function film(page: Page) {
  const asked: { full: boolean }[] = [];
  await page.route('**/api/devices/*/live', async (route) => {
    if (route.request().method() !== 'POST') return route.fallback();
    const { offer, full } = route.request().postDataJSON();
    asked.push({ full });
    const answer = await play(page, offer);
    await route.fulfill({ json: { id: '00000000-0000-0000-0000-000000000001', answer, until: new Date(Date.now() + 1_800_000), watching: ['Dominique Durand', 'Julie'] } });
  });
  const closed: string[] = [];
  await page.route('**/api/live/0*', (route) => {
    if (route.request().method() === 'DELETE') closed.push(route.request().url());
    return route.fulfill({ status: 204 });
  });
  return { asked, closed };
}

test('allumer le direct, regarder la caméra, puis l\'éteindre', async ({ page }) => {
  test.slow();
  const user = await signUp(page);
  const device = await user.addDevice('Entrée', (await user.addPlace('Maison')).id);
  page.on('close', plugIn(device, undefined, false, true));
  const { asked, closed } = await film(page);
  await page.goto('/');
  await expect(page.getByRole('button', { name: 'Mon profil' })).toBeVisible();
  await expect(async () => {
    await page.goto(`/devices/${device.deviceId}`);
    await expect(page.getByRole('tab', { name: 'Direct' })).toBeVisible({ timeout: 3000 });
  }).toPass({ timeout: 30_000 });
  // Éteint, il n'est pas ce que la page montre d'abord.
  await expect(page.getByRole('tab', { name: 'Commandes' })).toHaveAttribute('aria-selected', 'true');
  await openTab(page, 'Direct');
  const live = page.getByRole('region', { name: 'Direct' });
  await expect(live.getByText('Le direct est éteint')).toBeVisible();
  await shot(page, 'direct-eteint');

  await live.getByRole('button', { name: 'Allumer le direct' }).click();
  const dialog = page.getByRole('dialog');
  await expect(dialog.getByText('Dominique Durand')).toBeVisible();
  await shot(page, 'direct-allumer');
  await dialog.getByLabel('Votre mot de passe Kiwibi').fill(password);
  await dialog.getByRole('button', { name: 'Allumer' }).click();
  await expect(dialog).toBeHidden();

  await expect(live.getByText("Rien n'est enregistré.")).toBeVisible();
  await shot(page, 'direct-pret');
  await live.getByRole('button', { name: 'Voir le direct' }).click();
  await expect(live.getByText('En direct', { exact: true })).toBeVisible({ timeout: 15_000 });
  await expect(live.getByText('2 personnes regardent')).toBeVisible();
  await expect.poll(() => live.locator('video').evaluate((v: HTMLVideoElement) => v.videoWidth > 0 && v.muted && v.currentTime > 0)).toBe(true);
  await shot(page, 'direct-regarde');
  await live.getByRole('button', { name: 'Haute définition' }).click();
  await expect.poll(() => asked.map((a) => a.full)).toEqual([false, true]);
  await expect(live.getByText('En direct', { exact: true })).toBeVisible({ timeout: 15_000 });

  // Quitter la page rend la caméra.
  await openJournal(page, 'Réglages');
  await expect.poll(() => closed.length).toBe(2);
  await expect(page.getByText('Direct allumé : non → oui')).toBeVisible();
  await openTab(page, 'Direct');
  await live.getByRole('button', { name: 'Éteindre le direct' }).click();
  await dialog.getByRole('button', { name: 'Éteindre le direct' }).click();
  await expect(live.getByText('Le direct est éteint')).toBeVisible();
});

test("la caméra d'un écran mural : la permettre, la toucher, prolonger, et l'accord retiré", async ({ page, browser }, info) => {
  test.slow();
  const user = await signUp(page);
  const home = await user.addPlace('Maison');
  const device = await user.addDevice('Entrée', home.id);
  page.on('close', plugIn(device, undefined, true, true));
  const wall = await user.addWall('Tablette', [], { widgets: [{ kind: 'clock', size: 2 }, { kind: 'photo', size: 2, deviceId: device.deviceId }] });
  await page.goto('/');
  await expect(async () => {
    await page.goto(`/devices/${device.deviceId}`);
    await expect(page.getByRole('tab', { name: 'Direct' })).toBeVisible({ timeout: 3000 });
  }).toPass({ timeout: 30_000 });

  // Éteint sur la caméra : rien à permettre, mais on dit où l'allumer.
  const openWidget = async () => {
    await page.goto(`/walls/${wall.id}`);
    const widget = page.getByRole('listitem', { name: 'Dernière photo : Entrée' });
    await widget.getByRole('button', { name: /^Actions/ }).click();
    await page.getByRole('menu').getByRole('button', { name: 'Régler' }).click();
  };
  const settings = page.getByRole('dialog', { name: 'Régler un widget' });
  const allow = settings.getByRole('switch', { name: 'Voir en direct en touchant la photo' });
  await openWidget();
  await expect(allow).toBeDisabled();
  await expect(settings.getByRole('link', { name: "L'allumer sur sa fiche" })).toHaveAttribute('href', `/devices/${device.deviceId}?tab=live`);
  await shot(page, 'mur-direct-eteint');

  await page.goto(`/devices/${device.deviceId}?tab=live`);
  await page.getByRole('button', { name: 'Allumer le direct' }).click();
  await page.getByRole('dialog').getByLabel('Votre mot de passe Kiwibi').fill(password);
  await page.getByRole('dialog').getByRole('button', { name: 'Allumer' }).click();
  await expect(page.getByRole('dialog')).toBeHidden();

  const mobile = info.project.name === 'mobile';
  const tablet = await browser.newContext(mobile ? { viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true } : { viewport: { width: 1180, height: 820 } });
  const screen = await tablet.newPage();
  await screen.goto(wall.address);
  const camera = screen.getByRole('article').filter({ hasText: 'Entrée' });
  await expect(camera).toBeVisible();
  await expect(camera.getByRole('button', { name: 'Voir en direct' })).toHaveCount(0);

  await openWidget();
  await allow.check();
  await shot(page, 'mur-direct-permis');
  await settings.getByRole('button', { name: 'Valider' }).click();
  await expect(settings).toBeHidden();
  await page.getByRole('button', { name: 'Enregistrer' }).click();
  const confirm = page.getByRole('dialog', { name: 'Permettre le direct sur cet écran' });
  await expect(confirm.getByText('Toute personne devant cette tablette')).toBeVisible();
  await confirm.getByLabel('Votre mot de passe Kiwibi').fill('faux');
  await confirm.getByRole('button', { name: 'Permettre' }).click();
  await expect(confirm.getByRole('alert')).toBeVisible();
  await shot(page, 'mur-mot-de-passe');
  await confirm.getByLabel('Votre mot de passe Kiwibi').fill(password);
  await confirm.getByRole('button', { name: 'Permettre' }).click();
  await expect(page).toHaveURL(/\/walls$/);

  // Quelqu'un passe : le cadre le dit, rien ne démarre seul.
  await page.goto(`/devices/${device.deviceId}`);
  await openOrders(page);
  await page.getByRole('button', { name: 'Prendre une photo', exact: true }).click();
  await screen.reload();
  await expect(camera.getByText("Quelqu'un est passé")).toBeVisible({ timeout: 30_000 });
  await expect(camera.getByRole('img')).toBeVisible();
  await expect(screen.getByRole('dialog')).toHaveCount(0);
  await shot(screen, 'mur-passe');

  const said: { more: boolean }[] = [];
  const closed: string[] = [];
  let works = false;
  await screen.route('**/api/wall/widgets/1/live', async (route) => {
    if (!works) return route.fulfill({ status: 409, json: { detail: "La caméra n'a pas envoyé d'image." } });
    const { offer, ...rest } = route.request().postDataJSON();
    expect(rest).toEqual({});
    await route.fulfill({ json: { id: '00000000-0000-0000-0000-000000000002', answer: await play(screen, offer), left: 120, more: true } });
  });
  await screen.route('**/api/wall/live/0*', (route) => {
    if (route.request().method() === 'DELETE') {
      closed.push(route.request().url());
      return route.fulfill({ status: 204 });
    }
    said.push(route.request().postDataJSON());
    return route.fulfill({ json: { id: '00000000-0000-0000-0000-000000000002', answer: null, left: said.at(-1)!.more ? 120 : 14, more: true } });
  });

  // Pas d'image : on le dit, et on peut réessayer.
  await camera.getByRole('img').click();
  const live = screen.getByRole('dialog');
  await expect(live.getByText("La vidéo n'arrive pas")).toBeVisible();
  await shot(screen, 'mur-echec');
  works = true;
  await live.getByRole('button', { name: 'Réessayer' }).click();
  await expect(screen.getByRole('dialog', { name: 'Entrée, en direct' })).toBeVisible({ timeout: 15_000 });
  await expect(live.getByText(/^Encore 1 min \d\d s$/)).toBeVisible();
  await expect.poll(() => live.locator('video').evaluate((v: HTMLVideoElement) => v.videoWidth > 0 && v.muted && v.currentTime > 0)).toBe(true);
  // Par-dessus tout l'écran, sans rien qui dépasse.
  const box = (await live.boundingBox())!;
  const size = screen.viewportSize()!;
  expect([box.x, box.y, Math.round(box.width), Math.round(box.height)]).toEqual([0, 0, size.width, size.height]);
  await shot(screen, 'mur-direct');

  // Bientôt fini : un geste suffit pour continuer.
  await expect(live.getByText(/^Le direct se ferme dans \d+ s$/)).toBeVisible({ timeout: 15_000 });
  await shot(screen, 'mur-bientot-fini');
  await live.getByRole('button', { name: 'Encore 2 minutes' }).click();
  await expect(live.getByText(/^Encore 1 min \d\d s$|^Encore 2 min 00 s$/)).toBeVisible();
  expect(said.at(-1)).toEqual({ more: true });
  await live.getByRole('button', { name: 'Fermer' }).click();
  await expect(live).toHaveCount(0);
  await expect.poll(() => closed.length).toBe(1);

  // Direct éteint sur la caméra pendant qu'on regarde : l'écran se referme de lui-même.
  await camera.getByRole('button', { name: 'Voir en direct' }).click();
  await expect(screen.getByRole('dialog', { name: 'Entrée, en direct' })).toBeVisible({ timeout: 15_000 });
  await page.goto(`/devices/${device.deviceId}?tab=live`);
  await page.getByRole('button', { name: 'Éteindre le direct' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Éteindre le direct' }).click();
  await expect(live).toHaveCount(0, { timeout: 15_000 });
  await expect(screen.getByText('Le direct a été arrêté.')).toBeVisible();
  await expect(camera.getByRole('button', { name: 'Voir en direct' })).toHaveCount(0);
  await tablet.close();
});
