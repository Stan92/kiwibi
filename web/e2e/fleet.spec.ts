import { execFileSync } from 'node:child_process';
import { expect, test } from '@playwright/test';
import { goTo, openTab, plugIn, signUp } from './kiwibi';

/** Des coupures écrites directement au journal, comme si la carte avait décroché plusieurs fois ce matin. */
function cut(deviceId: string, times: number): void {
  execFileSync('docker', ['exec', 'kiwibi-postgres', 'psql', '-U', 'kiwibi', '-d', 'kiwibi_e2e', '-c', `
    INSERT INTO "Events" ("Id", "AccountId", "DeviceId", "Type", "Data", "At")
    SELECT gen_random_uuid(), d."AccountId", d."Id", 'Offline', '{}'::jsonb, now() - make_interval(mins => 10 * i)
    FROM "Devices" d, generate_series(1, ${times}) i WHERE d."Id" = '${deviceId}'`]);
}

test("l'état du parc se lit depuis le menu et sur la fiche d'une carte", async ({ page }, info) => {
  test.slow();
  const user = await signUp(page);
  const place = await user.addPlace('Salon');
  const access = await user.addDevice('Lampe', place.id);
  await user.addDevice('Jamais branchée', place.id);
  const unplug = plugIn(access);
  try {
    await page.goto(`/devices/${access.deviceId}`);
    await expect(page.getByText('En ligne', { exact: true }).first()).toBeVisible({ timeout: 30_000 });

    await goTo(page, 'État du parc');
    await expect(page).toHaveURL('/fleet');
    await expect(page.getByText('Aucune carte à regarder : tout va bien.')).toBeVisible();
    await expect(page.getByText('Sur les 7 derniers jours. À surveiller : 5 coupures en 24 h')).toBeVisible();
    // Une carte jamais branchée ne compte pas.
    await page.getByText('1 carte en bon état').click();
    await expect(page.getByRole('link', { name: 'Lampe' })).toBeVisible();
    await expect(page.getByRole('link', { name: 'Jamais branchée' })).toHaveCount(0);
    if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/etat-du-parc-${info.project.name}.png`, fullPage: true });

    // Sur la fiche : la carte « État », sans pastille pour une carte en bon état.
    await page.getByRole('link', { name: 'Lampe' }).click();
    await openTab(page, 'Mesures');
    const state = page.getByRole('region', { name: 'État', exact: true });
    await expect(state).toContainText('0 depuis hier, 0 en 7 jours');
    await expect(state).toContainText("pas encore calculé (moins d'un jour)");
    await expect(page.locator('.kb-health')).toHaveCount(0);

    // Cinq coupures ce matin : à surveiller, avec la raison, et la pastille sur la fiche.
    cut(access.deviceId, 5);
    await page.goto('/fleet');
    const row = page.getByRole('listitem').filter({ hasText: 'Lampe' }).first();
    await expect(row).toContainText('5 coupures depuis hier');
    await expect(row).toContainText('À surveiller');
    if (process.env['SHOTS']) await page.screenshot({ path: `${process.env['SHOTS']}/etat-du-parc-surveiller-${info.project.name}.png`, fullPage: true });
    await row.getByRole('link', { name: 'Lampe' }).click();
    await expect(page.locator('.kb-health')).toHaveText('À surveiller');
  } finally {
    unplug();
  }
});
