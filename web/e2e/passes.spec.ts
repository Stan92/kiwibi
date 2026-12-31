import { Page, expect, test } from '@playwright/test';
import { described, plugIn, signUp } from './kiwibi';

const shot = async (page: Page, name: string) => {
  if (!process.env['SHOTS']) return;
  await page.waitForTimeout(500);
  await page.screenshot({ path: `${process.env['SHOTS']}/${name}-${test.info().project.name}.png`, fullPage: true });
};

test("un voisin reçoit quelques boutons pour une semaine, sur un seul téléphone, jusqu'à ce qu'on les lui retire", async ({ page, browser }) => {
  test.slow();   // l'ampoule simulée répond après une seconde au moins
  const user = await signUp(page);
  const home = await user.addPlace('Maison');
  const gateway = await user.addDevice('Home', home.id);
  const unplug = plugIn(gateway, '../tools/Kiwibi.Simulator/contrat-ampoules.json');
  try {
    await page.goto(`/devices/${gateway.deviceId}`);
    await described(page);
    await page.goto('/users');
    await page.getByRole('tab', { name: 'Accès de passage' }).click();
    await expect(page).toHaveURL(/tab=passes/);
    await shot(page, 'passage-vide');
    await page.getByRole('button', { name: 'Donner un accès' }).click();

    const dialog = page.getByRole('dialog', { name: 'Donner un accès' });
    const bulb = dialog.getByRole('checkbox', { name: 'Salon, Home' });
    await expect(bulb).toBeVisible({ timeout: 15_000 });
    // Rien n'est coché d'avance : la fenêtre le dit, et reste ouverte.
    await dialog.getByRole('textbox', { name: 'Pour qui ?' }).fill('Voisine');
    await dialog.getByRole('button', { name: 'Créer le lien' }).click();
    await expect(dialog.getByRole('alert')).toContainText('Choisissez au moins une chose à confier.');
    await bulb.check();
    await dialog.getByRole('switch', { name: 'Seulement à certaines heures' }).check();
    await expect(dialog.getByRole('group', { name: 'Première heure' })).toBeVisible();
    await shot(page, 'passage-donner');
    await dialog.getByRole('switch', { name: 'Seulement à certaines heures' }).uncheck();
    await dialog.getByRole('button', { name: 'Créer le lien' }).click();

    const given = page.getByRole('dialog', { name: 'Le lien de « Voisine »' });
    const address = await given.getByRole('textbox', { name: 'Lien à envoyer' }).inputValue();
    expect(address).toMatch(/\/pass#.{20,}$/);
    await shot(page, 'passage-lien');
    await given.getByRole('button', { name: 'Terminé' }).click();
    const row = page.getByRole('listitem', { name: 'Voisine' });
    await expect(row).toContainText('Pas encore ouvert');

    // Le téléphone de la voisine. Ouvrir l'adresse ne prend rien : il faut toucher « Ouvrir ».
    const phone = await browser.newContext({ viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true });
    const guest = await phone.newPage();
    await guest.goto(address);
    await expect(guest.getByRole('heading', { name: 'On vous confie un accès' })).toBeVisible();
    await shot(guest, 'passage-ouvrir');
    await guest.getByRole('button', { name: 'Ouvrir' }).click();
    await expect(guest.getByRole('heading', { name: 'Bonjour' })).toBeVisible();
    await expect(guest.getByText('Chez Dominique · Maison')).toBeVisible();
    const lamp = guest.getByRole('article').filter({ hasText: 'Salon' });
    await expect(lamp).toContainText('Allumée · 80 %', { timeout: 15_000 });
    await expect(guest.getByRole('article')).toHaveCount(1);
    await lamp.getByRole('switch', { name: 'Salon' }).uncheck();
    await expect(guest.getByRole('status')).toContainText('Envoyé : Salon : éteinte');
    await expect(lamp).toContainText('Éteinte', { timeout: 20_000 });
    await shot(guest, 'passage-invite');

    // Rouvert par le même lien ou par l'accueil : toujours sa page, jamais le reste de Kiwibi.
    await guest.goto('/dashboard');
    await expect(guest).toHaveURL(/\/pass$/);
    await expect(guest.getByRole('heading', { name: 'Bonjour' })).toBeVisible();
    await guest.goto('about:blank');
    await guest.goto(address);
    await expect(guest.getByRole('heading', { name: 'Bonjour' })).toBeVisible();

    // Un second téléphone arrive trop tard.
    const other = await browser.newContext();
    const late = await other.newPage();
    await late.goto(address);
    await late.getByRole('button', { name: 'Ouvrir' }).click();
    await expect(late.getByRole('alert')).toBeVisible();
    await other.close();

    // Chez qui l'a donné : vue, et ce qu'elle a fait. Puis l'accès est retiré.
    await page.reload();
    await expect(row).toContainText('1 commande');
    await shot(page, 'passage-liste');
    await row.getByRole('button', { name: "Retirer l'accès de Voisine" }).click();
    await page.getByRole('dialog').getByRole('button', { name: 'Retirer' }).click();
    await expect(page.getByRole('heading', { name: 'Terminés' })).toBeVisible();
    // Son téléphone le dit seul, sans rien toucher ; puis encore une fois rouvert.
    await expect(guest.getByRole('heading', { name: 'Accès terminé' })).toBeVisible({ timeout: 30_000 });
    await guest.reload();
    await expect(guest.getByRole('heading', { name: 'Accès terminé' })).toBeVisible();
    await shot(guest, 'passage-termine');
    await phone.close();
  } finally {
    unplug();
  }
});
