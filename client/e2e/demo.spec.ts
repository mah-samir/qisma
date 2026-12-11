import { expect, test } from '@playwright/test';

test('a visitor tries the demo and settles one payment', async ({ page }) => {
  await page.goto('/');
  await page.getByRole('button', { name: 'Try the demo' }).click();

  await expect(page.getByRole('heading', { name: 'Your groups' })).toBeVisible();
  await expect(page.getByText("You're in the demo")).toBeVisible();
  await page.getByRole('link', { name: /Dahab trip/ }).click();

  await page.getByRole('link', { name: 'Balances' }).click();
  const payments = page.getByRole('button', { name: 'Mark paid' });
  await expect(payments).toHaveCount(3);

  await payments.first().click();
  await page.getByRole('button', { name: 'Record payment' }).click();
  await expect(payments).toHaveCount(2);

  await page.getByRole('link', { name: 'Activity' }).click();
  await expect(page.getByText(/recorded that .* paid/).first()).toBeVisible();
});
