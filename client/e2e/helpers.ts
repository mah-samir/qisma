import { expect, Page } from '@playwright/test';

export async function register(page: Page, name: string): Promise<string> {
  const email = `${name.toLowerCase()}-${crypto.randomUUID()}@example.com`;
  await page.goto('/register');
  await page.getByLabel('Your name').fill(name);
  await page.getByLabel('E-mail').fill(email);
  await page.getByLabel('Password').fill('playwright1');
  await page.getByRole('button', { name: 'Create account' }).click();
  await expect(page.getByRole('heading', { name: 'Your groups' })).toBeVisible();
  return email;
}

export async function createGroup(page: Page, name: string, people: string[]) {
  await page.getByRole('button', { name: 'New group' }).click();
  await page.getByLabel('Name', { exact: true }).fill(name);
  for (const [i, person] of people.entries()) {
    if (i > 0) await page.getByRole('button', { name: '+ Add a person' }).click();
    await page.getByRole('textbox', { name: `Person ${i + 2}`, exact: true }).fill(person);
  }
  await page.getByRole('button', { name: 'Create group' }).click();
  await expect(page.getByRole('heading', { level: 1, name })).toBeVisible();
}
