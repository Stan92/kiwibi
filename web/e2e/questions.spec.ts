import { Page, expect, test } from '@playwright/test';
import { signUp } from './kiwibi';

const shot = async (page: Page, name: string) => {
  if (!process.env['SHOTS']) return;
  await page.waitForTimeout(500);
  await page.screenshot({ path: `${process.env['SHOTS']}/${name}-${test.info().project.name}.png`, fullPage: true });
};

test('un automatisme demande d’abord, et ne fait la suite que si la réponse est Oui', async ({ page }) => {
  test.slow();
  const user = await signUp(page);
  await user.addDevice('Capteur', (await user.addPlace('Maison')).id);
  await page.goto('/modes');
  await page.getByRole('region', { name: 'Maison', exact: true }).getByRole('switch', { name: 'Se servir des modes ici' }).check();
  await expect(page.getByRole('button', { name: 'Régler « Absent »' })).toBeVisible();

  // Quand la maison passe en « Absent » : demander, puis passer en « Vacances ».
  await page.goto('/automations/new');
  const flow = page.getByRole('region', { name: 'Réglage du scénario' });
  const when = page.getByRole('region', { name: 'Quand' });
  await when.getByRole('button', { name: 'Le mode de la maison' }).click();
  await when.getByRole('button', { name: 'OK' }).click();
  await flow.getByRole('button', { name: /^Alors/ }).click();
  const add = page.getByRole('region', { name: 'Ajouter une étape' });
  await add.getByRole('button', { name: "Demander d'abord" }).click();
  const ask = page.getByRole('region', { name: "Demander d'abord" });
  await ask.getByRole('textbox', { name: 'La question' }).fill('Vous partez pour plusieurs jours ?');
  await expect(ask.getByRole('button', { name: '15 minutes' })).toHaveAttribute('aria-pressed', 'true');
  await ask.getByRole('button', { name: 'À moi' }).click();
  await ask.getByRole('button', { name: 'À toute la maison' }).click();
  await shot(page, 'question-reglage');
  await ask.getByRole('button', { name: 'OK' }).click();
  await flow.getByRole('button', { name: /^Si la réponse est Oui/ }).click();
  // Une seule question par scénario.
  await expect(add.getByRole('button', { name: "Demander d'abord" })).toHaveCount(0);
  await add.getByRole('button', { name: 'Changer le mode de la maison' }).click();
  const then = page.getByRole('region', { name: 'Changer le mode de la maison' });
  await then.getByRole('button', { name: 'Vacances' }).click();
  await then.getByRole('button', { name: 'OK' }).click();
  await flow.getByLabel('Nom du scénario').fill('Longue absence');
  await expect(flow.getByRole('status')).toContainText('si Oui : passer « Maison » en « Vacances »');
  await shot(page, 'question-frise');
  await flow.getByRole('button', { name: 'Enregistrer' }).click();
  await expect(page.getByRole('listitem', { name: 'Longue absence' })).toBeVisible();

  // La maison passe en « Absent » : la question arrive sur l'accueil.
  await page.goto('/dashboard');
  const row = page.getByRole('group', { name: 'Mode de la maison' });
  const dialog = page.getByRole('dialog');
  const leave = async () => {
    await row.getByRole('button', { name: 'Absent' }).click();
    await dialog.getByRole('button', { name: 'Changer de mode' }).click();
    await expect(dialog).toBeHidden();
  };
  await leave();
  const asked = page.getByRole('region', { name: 'Kiwibi vous demande' });
  await expect(asked).toContainText('Vous partez pour plusieurs jours ?', { timeout: 15_000 });
  await shot(page, 'question-accueil');
  await asked.getByRole('link', { name: 'Répondre' }).click();

  const question = page.getByRole('region', { name: 'Vous partez pour plusieurs jours ?' });
  await expect(question).toContainText('Passer « Maison » en « Vacances »');
  await expect(question).toContainText('encore 15 minutes');
  await shot(page, 'question-repondre');
  await question.getByRole('button', { name: 'Oui' }).click();
  await expect(question.getByRole('status')).toContainText("a répondu Oui");
  await expect(question.getByRole('status')).toContainText("C'est fait.", { timeout: 15_000 });
  await shot(page, 'question-oui');
  await page.goto('/dashboard');
  await expect(row.getByRole('button', { name: 'Vacances' })).toHaveAttribute('aria-pressed', 'true');
  await expect(asked).toHaveCount(0);
});
