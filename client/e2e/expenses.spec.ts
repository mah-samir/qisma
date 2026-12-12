import { expect, test } from '@playwright/test';
import { createGroup, register } from './helpers';

test('an exact split shows what is left to assign and only saves when it adds up', async ({ page }) => {
  await register(page, 'Sara');
  await createGroup(page, 'Flat 12', ['Omar']);

  await page.getByRole('button', { name: 'Add expense' }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('What was it for?').fill('Internet');
  await dialog.getByLabel('Amount', { exact: true }).fill('300');
  await dialog.getByText('By amount').click();
  await dialog.getByLabel('Amount for You').fill('100');
  await dialog.getByLabel('Amount for Omar').fill('150');
  await expect(dialog.getByRole('status')).toHaveText(/EGP\s50\.00 left to assign/);

  await dialog.getByRole('button', { name: 'Add expense' }).click();
  await expect(dialog.getByRole('alert')).toBeVisible();

  await dialog.getByLabel('Amount for You').fill('150');
  await expect(dialog.getByRole('status')).toHaveCount(0);
  await dialog.getByRole('button', { name: 'Add expense' }).click();

  await expect(page.getByRole('dialog')).toHaveCount(0);
  await expect(page.getByRole('button', { name: 'Edit Internet' })).toBeVisible();
  await expect(page.getByText('You are owed').first()).toBeVisible();
  await expect(page.getByText(/EGP\s150\.00/).first()).toBeVisible();
});

test('a deleted expense can be brought back', async ({ page }) => {
  await register(page, 'Nour');
  await createGroup(page, 'Dinner', ['Karim']);

  await page.getByRole('button', { name: 'Add expense' }).click();
  await page.getByLabel('What was it for?').fill('Pizza');
  await page.getByLabel('Amount', { exact: true }).fill('240');
  await page.getByRole('dialog').getByRole('button', { name: 'Add expense' }).click();

  await page.getByRole('button', { name: 'Edit Pizza' }).click();
  await page.getByRole('button', { name: 'Delete', exact: true }).click();
  await expect(page.getByText('Deleted “Pizza”.')).toBeVisible();
  await page.getByRole('button', { name: 'Undo' }).click();
  await expect(page.getByRole('button', { name: 'Edit Pizza' })).toBeVisible();
});
