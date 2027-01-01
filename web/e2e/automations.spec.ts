import { Page, expect, test } from '@playwright/test';
import { addKey, choose, goTo, openTab, plugIn, setTime, signUp } from './kiwibi';

const shot = async (page: Page, name: string) => {
  if (!process.env['SHOTS']) return;
  await page.waitForTimeout(400);
  await page.screenshot({ path: `${process.env['SHOTS']}/${name}.png`, fullPage: true });
};
/** Dans « Ajouter une étape » : une commande, un message, ou une condition. */
const addStep = (page: Page, what: string) => page.getByRole('region', { name: 'Ajouter une étape' }).getByRole('button', { name: what }).click();
const narrow = (page: Page) => page.evaluate(() => document.documentElement.scrollWidth - innerWidth);

test('composer un scénario, le voir partir, le modifier, le suspendre puis le supprimer', async ({ page }, info) => {
  test.slow();   // le départ, puis la réponse de la carte, attendent chacun un passage de Kiwibi
  const user = await signUp(page);
  const place = (await user.addPlace('Cave')).id;
  const [sensor, fan] = [await user.addDevice('Capteur', place), await user.addDevice('Ventilateur', place)];
  const unplug = [plugIn(sensor), plugIn(fan)];
  try {
    await page.goto('/devices');
    await goTo(page, 'Automatismes');
    await expect(page.getByRole('heading', { name: 'Aucun scénario' })).toBeVisible();
    // Les deux cartes se sont annoncées : elles ont des mesures et des commandes. L'appareil se choisit d'abord ;
    // ensuite, Kiwibi ne propose que ce qu'il sait faire.
    await expect(async () => {
      await page.goto('/automations/new');
      const quand = page.getByRole('region', { name: 'Quand' });
      await expect(quand.getByRole('button', { name: 'Une mesure' })).toBeHidden();
      await quand.getByLabel('Appareil surveillé').selectOption({ label: 'Capteur (Cave)' });
      await expect(quand.getByRole('button', { name: 'Une mesure' })).toBeEnabled({ timeout: 2_000 });
    }).toPass({ timeout: 30_000 });
    await page.goto('/automations/new');

    const flow = page.getByRole('region', { name: 'Réglage du scénario' });
    const save = flow.getByRole('button', { name: 'Enregistrer' });
    await expect(flow.getByText('À compléter : le déclencheur, une étape.')).toBeVisible();
    await expect(save).toBeDisabled();

    // Toujours vrai : la carte simulée mesure une vingtaine de degrés.
    const when = page.getByRole('region', { name: 'Quand' });
    await when.getByLabel('Appareil surveillé').selectOption({ label: 'Capteur (Cave)' });
    await when.getByLabel('Mesure').selectOption('temperature');
    await when.getByLabel(/^Seuil/).fill('-20');
    await shot(page, `scenario-quand-${info.project.name}`);
    await when.getByRole('button', { name: 'OK' }).click();
    await expect(when).toBeHidden();

    await flow.getByRole('button', { name: /^Alors/ }).click();
    await shot(page, `scenario-ajouter-${info.project.name}`);
    await addStep(page, 'Commander un appareil');
    const then = page.getByRole('region', { name: 'Alors', exact: true });
    await then.getByLabel('Appareil', { exact: true }).selectOption({ label: 'Ventilateur (Cave)' });
    // Ce qui ne se prépare pas n'est pas proposé.
    await expect(then.getByLabel('Commande').locator('option', { hasText: /dessin|éteindre/i })).toHaveCount(0);
    await then.getByLabel('Commande').selectOption('switch');
    await then.getByLabel('État').selectOption({ label: 'Allumer' });
    await then.getByRole('button', { name: 'OK' }).click();

    await flow.getByRole('button', { name: 'Ajouter une étape ici' }).first().click();
    await addStep(page, 'Seulement si…');
    const only = page.getByRole('region', { name: 'Seulement si' });
    await only.getByRole('button', { name: 'Certaines heures' }).click();
    // Deux fois la même heure : aucune plage.
    await setTime(only.getByRole('group', { name: 'De', exact: true }), '23:00');
    await expect(flow.getByText('À compléter : les jours ou les heures.')).toBeVisible();
    await only.getByRole('button', { name: 'Retirer' }).click();

    // Le second seuil doit être plus bas.
    await flow.getByRole('button', { name: /Et après/ }).click();
    const back = page.getByRole('region', { name: 'Et après, quand' });
    await back.getByLabel(/redescend sous/).fill('-10');
    await expect(flow.getByText("À compléter : l'étape « Et après ».")).toBeVisible();
    await back.getByLabel(/redescend sous/).fill('-30');
    await back.getByRole('button', { name: 'OK' }).click();
    await flow.getByRole('button', { name: /^Alors À choisir/ }).click();
    await addStep(page, 'Commander un appareil');
    const last = page.getByRole('region', { name: 'Et après, alors' });
    await last.getByLabel('Appareil', { exact: true }).selectOption({ label: 'Ventilateur (Cave)' });
    await last.getByLabel('Commande').selectOption('switch');
    await last.getByLabel('État').selectOption({ label: 'Éteindre' });
    await last.getByRole('button', { name: 'OK' }).click();

    await flow.getByLabel('Nom du scénario').fill('Aérer la cave');
    await expect(flow.getByRole('status')).toContainText('En clair : quand « Capteur » : température au-dessus de -20 °C, alors Ventilateur');
    await expect(flow.getByRole('status')).toContainText('Puis, quand la mesure redescend sous -30 °C');
    // Un fil entre deux blocs : quand, alors, et après quand, alors.
    await expect(flow.locator('.link')).toHaveCount(3);
    expect(await narrow(page)).toBeLessThanOrEqual(0);
    await shot(page, `scenario-${info.project.name}`);
    if (process.env['SHOTS']) {
      await page.evaluate(() => document.documentElement.setAttribute('data-bs-theme', 'dark'));
      await shot(page, `scenario-sombre-${info.project.name}`);
      await page.evaluate(() => document.documentElement.removeAttribute('data-bs-theme'));
    }
    await save.click();

    const row = page.getByRole('listitem', { name: 'Aérer la cave' });
    await expect(row.getByText(/^Parti le .*\s: fait$/)).toBeVisible({ timeout: 30_000 });
    await expect(row).toContainText('quand « Capteur »');
    expect(await narrow(page)).toBeLessThanOrEqual(0);
    await shot(page, `automatismes-${info.project.name}`);

    // Rouvert, il montre ses départs ; quitter sans enregistrer se confirme.
    await row.getByRole('link', { name: 'Aérer la cave' }).click();
    await expect(page.getByRole('region', { name: "Ce qui s'est passé" }).getByRole('button', { name: /Tout s'est bien passé/ })).toBeVisible();
    await flow.getByLabel('Nom du scénario').fill('Autre nom');
    await page.getByRole('navigation', { name: "Fil d'Ariane" }).getByRole('link', { name: 'Automatismes' }).click();
    const dialog = page.getByRole('dialog');
    await dialog.getByRole('button', { name: 'Annuler' }).click();
    await expect(dialog).toBeHidden();
    await expect(flow.getByLabel('Nom du scénario')).toHaveValue('Autre nom');
    await page.getByRole('navigation', { name: "Fil d'Ariane" }).getByRole('link', { name: 'Automatismes' }).click();
    await dialog.getByRole('button', { name: 'Quitter' }).click();
    await expect(row).toBeVisible();

    await choose(row, 'Suspendre Aérer la cave');
    await expect(row.getByText('Suspendu')).toBeVisible();
    await choose(row, 'Mettre Aérer la cave à la corbeille');
    await dialog.getByRole('button', { name: 'Mettre à la corbeille' }).click();
    await expect(dialog).toBeHidden();
    await expect(page.getByRole('heading', { name: 'Aucun scénario' })).toBeVisible();
  } finally {
    unplug.forEach((stop) => stop());
  }
});

test("créer un scénario en le demandant à l'assistant", async ({ page }, info) => {
  const user = await signUp(page);
  const card = await user.addDevice('Cave', (await user.addPlace('Sous-sol')).id);
  const unplug = plugIn(card);
  try {
    await page.goto('/devices');
    await addKey(page, 'sk-essai-valide-0123456789wxyz');
    // L'assistant ne voit une mesure qu'une fois reçue.
    await page.goto(`/devices/${card.deviceId}`);
    await expect(page.getByText(/°C/).first()).toBeVisible({ timeout: 20_000 });
    await page.goto('/automations');
    await expect(page.getByRole('heading', { name: 'Aucun scénario' })).toBeVisible();

    await page.getByRole('button', { name: 'Assistant', exact: true }).click();
    const panel = page.getByRole('region', { name: 'Assistant' });
    await panel.getByRole('button', { name: "J'ai compris" }).click();
    const field = panel.getByLabel('Votre question');
    await field.fill('Si la température dépasse 45 degrés, allume le ventilateur');
    await field.press('Enter');
    const sheet = panel.getByRole('group', { name: /^Scénario proposé/ });
    await expect(sheet).toContainText('quand « Cave » : température au-dessus de 45 °C, alors Cave', { timeout: 15_000 });
    await expect(sheet).toContainText('redescend sous 40 °C');
    await shot(page, `fiche-scenario-${info.project.name}`);
    await sheet.getByRole('button', { name: 'Créer le scénario' }).click();
    await expect(sheet.getByText('Scénario créé.')).toBeVisible();
    // La page dessous se met à jour d'elle-même.
    await expect(page.getByRole('listitem', { name: 'Température, Cave' })).toBeAttached({ timeout: 15_000 });
  } finally {
    unplug();
  }
});

test("allumer l'ampoule d'une passerelle par un scénario, et l'éteindre à une heure dite", async ({ page }, info) => {
  test.slow();   // le départ, puis la réponse de l'ampoule, attendent chacun un passage de Kiwibi
  const user = await signUp(page);
  const place = (await user.addPlace('Maison')).id;
  const [sensor, home] = [await user.addDevice('Capteur', place), await user.addDevice('Home', place)];
  const unplug = [plugIn(sensor), plugIn(home, '../tools/Kiwibi.Simulator/contrat-ampoules.json')];
  try {
    const then = page.getByRole('region', { name: 'Alors', exact: true });
    const flow = page.getByRole('region', { name: 'Réglage du scénario' });
    await expect(async () => {
      await page.goto('/automations/new');
      const when = page.getByRole('region', { name: 'Quand' });
      await when.getByLabel('Appareil surveillé').selectOption({ label: 'Capteur (Maison)' }, { timeout: 2_000 });
      await when.getByLabel('Mesure').selectOption('temperature', { timeout: 2_000 });
      await when.getByLabel(/^Seuil/).fill('-20');
      await when.getByRole('button', { name: 'OK' }).click();
      await flow.getByRole('button', { name: /^Alors/ }).click();
      await addStep(page, 'Commander un appareil');
      await then.getByLabel('Appareil', { exact: true }).selectOption({ label: 'Salon' }, { timeout: 2_000 });
    }).toPass({ timeout: 40_000 });

    // Ce que l'ampoule comprend, sans ce qui se fait devant l'écran (la renommer, la retirer).
    await expect(then.getByLabel('Commande').locator('option')).toHaveText(['Choisir…', 'Allumer ou éteindre', 'Luminosité', 'Blanc', 'Couleur']);
    await then.getByLabel('Commande').selectOption('light.on');
    await then.getByLabel('Action').selectOption('Éteindre');
    await shot(page, `scenario-ampoule-${info.project.name}`);
    await then.getByRole('button', { name: 'OK' }).click();
    await flow.getByLabel('Nom du scénario').fill('Nuit');
    await expect(flow.getByRole('status')).toContainText('alors Salon (Home), éteindre.');
    expect(await narrow(page)).toBeLessThanOrEqual(0);
    await flow.getByRole('button', { name: 'Enregistrer' }).click();
    const row = page.getByRole('listitem', { name: 'Nuit' });
    await expect(row.getByText(/^Parti le .*\s: fait$/)).toBeVisible({ timeout: 40_000 });

    // Rouvert, le panneau retrouve l'ampoule et son geste.
    await row.getByRole('link', { name: 'Nuit' }).click();
    await flow.getByRole('button', { name: /^Alors/ }).click();
    await expect(then.getByLabel('Appareil', { exact: true }).locator('option:checked')).toHaveText('Salon');
    await expect(then.getByLabel('Action').locator('option:checked')).toHaveText('Éteindre');

    // Sur la page de la passerelle, la même chose à une heure dite.
    await page.goto(`/devices/${home.deviceId}`);
    await openTab(page, 'Automatismes');
    const card = page.getByRole('region', { name: 'Commandes programmées' });
    await card.getByRole('button', { name: 'Programmer' }).click();
    const dialog = page.getByRole('dialog');
    await dialog.getByLabel('Appareil').selectOption('Salon');
    await dialog.getByLabel('Commande').selectOption('light.brightness');
    await dialog.getByLabel(/^Luminosité/).fill('30');
    await setTime(dialog.getByRole('group', { name: 'Heure' }), '23:00');
    await shot(page, `programmer-ampoule-${info.project.name}`);
    await dialog.getByRole('button', { name: 'Programmer' }).click();
    await expect(dialog).toBeHidden();
    await expect(card.getByRole('row').filter({ hasText: 'Salon' })).toContainText('Luminosité : 30 %');
    await choose(card.getByRole('row').filter({ hasText: 'Salon' }), /^Modifier/);
    await expect(dialog.getByLabel('Appareil').locator('option:checked')).toHaveText('Salon');
    await expect(dialog.getByLabel(/^Luminosité/)).toHaveValue('30');
    await dialog.getByRole('button', { name: 'Annuler' }).click();
    await expect(dialog).toBeHidden();

    // Et toutes d'un coup.
    await card.getByRole('button', { name: 'Programmer' }).click();
    await dialog.getByLabel('Appareil').selectOption('Toutes les ampoules');
    await dialog.getByLabel('Commande').selectOption('light.on');
    await dialog.getByLabel('Action').selectOption('Éteindre');
    await setTime(dialog.getByRole('group', { name: 'Heure' }), '23:30');
    await dialog.getByRole('button', { name: 'Programmer' }).click();
    await expect(dialog).toBeHidden();
    await expect(card.getByRole('row').filter({ hasText: 'Toutes les ampoules' })).toContainText('Éteindre');
    await shot(page, `programmees-ampoules-${info.project.name}`);

    await page.goto('/automations?tab=calendar');
    await expect(page.getByText(/Salon \(Home\)/).first()).toBeAttached({ timeout: 15_000 });
    await shot(page, `calendrier-ampoule-${info.project.name}`);
  } finally {
    unplug.forEach((stop) => stop());
  }
});

test("une porte ouverte allume toutes les ampoules, et sa fermeture les éteint", async ({ page }, info) => {
  test.slow();
  const user = await signUp(page);
  const place = (await user.addPlace('Maison')).id;
  const [doors, home] = [await user.addDevice('Portes', place), await user.addDevice('Home', place)];
  const unplug = [plugIn(doors, '../tools/Kiwibi.Simulator/contrat-portes.json'), plugIn(home, '../tools/Kiwibi.Simulator/contrat-ampoules.json')];
  try {
    const [when, then] = [page.getByRole('region', { name: 'Quand', exact: true }), page.getByRole('region', { name: 'Alors', exact: true })];
    const flow = page.getByRole('region', { name: 'Réglage du scénario' });
    const all = { label: 'Toutes les ampoules' };
    await expect(async () => {
      await page.goto('/automations/new');
      await when.getByLabel('Appareil surveillé').selectOption({ label: 'Portes (Maison)' }, { timeout: 2_000 });
      await when.getByRole('button', { name: 'Un état' }).click({ timeout: 2_000 });
      await page.getByRole('button', { name: 'OK' }).click();
      await flow.getByRole('button', { name: /^Alors/ }).click();
      await addStep(page, 'Commander un appareil');
      await then.getByLabel('Appareil', { exact: true }).selectOption(all, { timeout: 2_000 });
    }).toPass({ timeout: 40_000 });
    await then.getByLabel('Commande').selectOption('light.on');
    await then.getByLabel('Action').selectOption('Allumer');
    // Sur un téléphone, le panneau ouvert couvre les blocs.
    await page.getByRole('button', { name: 'OK' }).click();

    await flow.getByRole('button', { name: /^Quand/ }).click();
    await expect(when.getByLabel('État surveillé').locator('option:checked')).toHaveText('Contact');
    await expect(when.getByLabel('Quand il vaut').locator('option:checked')).toHaveText('Ouverte');
    await when.getByLabel('Surveiller').selectOption('Salon');
    await page.getByRole('button', { name: 'OK' }).click();
    await flow.getByRole('button', { name: /Et après…/ }).click();
    await expect(page.getByText(/Rien à régler ici/)).toBeVisible();
    await page.getByRole('button', { name: 'OK' }).click();
    await flow.getByRole('button', { name: /^Alors/ }).last().click();
    await addStep(page, 'Commander un appareil');
    const last = page.getByRole('region', { name: 'Et après, alors' });
    await last.getByLabel('Appareil', { exact: true }).selectOption(all);
    await last.getByLabel('Commande').selectOption('light.on');
    await last.getByLabel('Action').selectOption('Éteindre');
    await page.getByRole('button', { name: 'OK' }).click();
    await flow.getByRole('button', { name: /^Quand/ }).click();
    await shot(page, `scenario-porte-${info.project.name}`);
    await page.getByRole('button', { name: 'OK' }).click();
    await expect(flow.getByRole('status')).toContainText(
      "quand « Portes » : Salon : Ouverte, alors Toutes les ampoules (Home), allumer. Puis, quand ce n'est plus le cas : Toutes les ampoules (Home), éteindre.");
    expect(await narrow(page)).toBeLessThanOrEqual(0);
    await flow.getByLabel('Nom du scénario').fill('Entrée');
    await flow.getByRole('button', { name: 'Enregistrer' }).click();

    // La porte simulée est déjà ouverte : il part, et dit quelle ampoule n'a pas répondu.
    const row = page.getByRole('listitem', { name: 'Entrée' });
    await expect(row.getByText(/non abouti \(Ampoule cd12 \(Home\)\s: ampoule injoignable\)/)).toBeVisible({ timeout: 40_000 });
    await row.getByRole('link', { name: 'Entrée' }).click();
    await flow.getByRole('button', { name: /^Alors/ }).first().click();
    await expect(then.getByLabel('Appareil', { exact: true }).locator('option:checked')).toHaveText('Toutes les ampoules');
    await expect(then.getByLabel('Action').locator('option:checked')).toHaveText('Allumer');
  } finally {
    unplug.forEach((stop) => stop());
  }
});

test("prévenir quelqu'un, seulement quand il fait nuit, puis à toute heure", async ({ page }, info) => {
  test.slow();
  const user = await signUp(page);
  const [cellar, attic] = [await user.addPlace('Cave', { latitude: 48.85, longitude: 2.35 }), await user.addPlace('Grenier')];
  const sensor = await user.addDevice('Capteur', cellar.id);
  await user.addDevice('Autre', attic.id);
  const unplug = plugIn(sensor);
  try {
    const flow = page.getByRole('region', { name: 'Réglage du scénario' });
    const when = page.getByRole('region', { name: 'Quand', exact: true });
    const ok = page.getByRole('button', { name: 'OK' });
    await expect(async () => {
      await page.goto('/automations/new');
      await when.getByLabel('Appareil surveillé').selectOption({ label: 'Capteur (Cave)' }, { timeout: 2_000 });
      await when.getByLabel('Mesure').selectOption('temperature', { timeout: 2_000 });
      await when.getByLabel(/^Seuil/).fill('-20');
      await ok.click();
    }).toPass({ timeout: 40_000 });

    await flow.getByRole('button', { name: /^Alors/ }).click();
    await addStep(page, "Prévenir quelqu'un");
    const tell = page.getByRole('region', { name: "Prévenir quelqu'un" });
    await expect(tell.getByRole('button', { name: 'Moi' })).toHaveAttribute('aria-pressed', 'true');
    await expect(flow.getByText('À compléter : une étape.')).toBeVisible();
    await tell.getByLabel('Message', { exact: true }).fill('Il fait ');
    await tell.getByRole('button', { name: '+ la valeur' }).click();
    await expect(tell.getByLabel('Message', { exact: true })).toHaveValue('Il fait {valeur}');
    await expect(tell.getByText(/Il fait -20/)).toBeVisible();
    await tell.getByRole('button', { name: 'Choisir' }).click();
    await tell.getByRole('checkbox', { name: 'Dominique Durand' }).uncheck();
    await expect(flow.getByText('À compléter : une étape.')).toBeVisible();
    await tell.getByRole('checkbox', { name: 'Dominique Durand' }).check();
    await shot(page, `scenario-prevenir-${info.project.name}`);
    expect(await narrow(page)).toBeLessThanOrEqual(0);
    await ok.click();
    // Le clavier revient au bloc un instant après : sinon, il pourrait reprendre la main au milieu de la suite.
    await expect(flow.getByRole('button', { name: /^Prévenir/ })).toBeFocused();
    await flow.getByLabel('Nom du scénario').fill('Cave trop chaude');

    // Le « + » se place au clavier, et sa liste rend la main où on l'a prise.
    const plus = flow.getByRole('button', { name: 'Ajouter une étape ici' }).first();
    await plus.press('Enter');
    await expect(page.getByRole('region', { name: 'Ajouter une étape' })).toBeFocused();
    await page.keyboard.press('Escape');
    await expect(plus).toBeFocused();
    await plus.press('Enter');
    await addStep(page, 'Seulement si…');
    const only = page.getByRole('region', { name: 'Seulement si' });
    await only.getByRole('button', { name: 'Quand il fait nuit' }).click();
    await expect(only.getByText(/La prochaine nuit\s: de \d\d:\d\d à \d\d:\d\d\./)).toBeVisible();
    await shot(page, `scenario-nuit-${info.project.name}`);
    await ok.click();
    await expect(only).toBeHidden();
    await expect(flow.getByRole('status')).toContainText('(tous les jours, quand il fait nuit), alors me prévenir : « Il fait {valeur} ».');
    await shot(page, `scenario-message-${info.project.name}`);
    if (process.env['SHOTS']) {
      await page.evaluate(() => document.documentElement.setAttribute('data-bs-theme', 'dark'));
      await shot(page, `scenario-message-sombre-${info.project.name}`);
      await page.evaluate(() => document.documentElement.removeAttribute('data-bs-theme'));
    }
    await flow.getByRole('button', { name: 'Enregistrer' }).click();

    // Rouvert, il a gardé la nuit et le message ; sans la nuit, il part.
    const row = page.getByRole('listitem', { name: 'Cave trop chaude' });
    await shot(page, `automatismes-message-${info.project.name}`);
    await row.getByRole('link', { name: 'Cave trop chaude' }).click();
    await flow.getByRole('button', { name: /^Seulement si/ }).click();
    await expect(only.getByRole('button', { name: 'Quand il fait nuit' })).toHaveAttribute('aria-pressed', 'true');
    await only.getByRole('button', { name: 'Retirer' }).click();
    await flow.getByRole('button', { name: /^Prévenir/ }).click();
    await expect(tell.getByRole('button', { name: 'Moi' })).toHaveAttribute('aria-pressed', 'true');
    await ok.click();
    await flow.getByRole('button', { name: 'Enregistrer' }).click();
    await expect(row.getByText(/^Parti le .*\s: message préparé pour moi$/)).toBeVisible({ timeout: 30_000 });

    // Un lieu sans position : Kiwibi demande où il est.
    await page.goto('/automations/new');
    await when.getByLabel('Appareil surveillé').selectOption({ label: 'Autre (Grenier)' });
    await ok.click();
    await flow.getByRole('button', { name: /^Alors/ }).click();
    await addStep(page, 'Seulement si…');
    await only.getByRole('button', { name: 'Quand il fait nuit' }).click();
    await expect(only.getByText(/ne connaît pas la position du lieu «\sGrenier\s»/)).toBeVisible();
    await only.getByRole('button', { name: 'Choisir la position' }).click();
    await expect(page.getByRole('dialog').getByRole('heading', { name: 'Modifier un lieu' })).toBeVisible();
    await shot(page, `scenario-sans-position-${info.project.name}`);
  } finally {
    unplug();
  }
});
