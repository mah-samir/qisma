import { expect, test } from '@playwright/test';
import { createGroup, register } from './helpers';

test('a friend joins through an invite link and takes over their seat', async ({ browser }) => {
  const owner = await browser.newPage();
  await register(owner, 'Laila');
  await createGroup(owner, 'Siwa trip', ['Omar']);

  await owner.getByRole('button', { name: 'Add expense' }).click();
  await owner.getByLabel('What was it for?').fill('Camp');
  await owner.getByLabel('Amount', { exact: true }).fill('2000');
  await owner.getByRole('dialog').getByRole('button', { name: 'Add expense' }).click();
  await expect(owner.getByRole('dialog')).toHaveCount(0);

  await owner.getByRole('button', { name: 'Invite', exact: true }).click();
  await owner.getByRole('button', { name: 'Create link' }).click();
  const link = await owner.getByLabel('Invite link').inputValue();
  expect(link).toContain('/join/');

  // A different person, in their own browser.
  const friendContext = await browser.newContext();
  const friend = await friendContext.newPage();
  await friend.goto(link.startsWith('http') ? new URL(link).pathname : link);
  await expect(friend.getByText("you'll join as Omar")).toBeVisible();
  await friend.getByRole('link', { name: 'Create account' }).click();
  await friend.getByLabel('Your name').fill('Omar Hassan');
  await friend.getByLabel('E-mail').fill(`omar-${crypto.randomUUID()}@example.com`);
  await friend.getByLabel('Password').fill('playwright1');
  await friend.getByRole('button', { name: 'Create account' }).click();

  await friend.getByRole('button', { name: 'Join the group' }).click();
  await expect(friend.getByRole('heading', { level: 1, name: 'Siwa trip' })).toBeVisible();
  await expect(friend.getByText('You owe').first()).toBeVisible();
  await expect(friend.getByText(/EGP\s1,000\.00/).first()).toBeVisible();
  await friendContext.close();
});
