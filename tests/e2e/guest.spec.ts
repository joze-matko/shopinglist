import { addItem, createList, expect, test } from './fixtures'

// Local-first behaviour without an account: everything works offline and survives reloads.
test('guest can create a list, add and check off items, and data survives reload', async ({ page }) => {
  await page.goto('/')
  await createList(page, 'Weekly groceries')
  await addItem(page, '2 kg apples')
  await addItem(page, 'Milk')
  await expect(page.getByRole('button', { name: 'apples 2 kg', exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Milk', exact: true })).toBeVisible()

  await page.getByRole('checkbox', { name: 'Mark Milk as bought' }).click()
  await expect(page.getByRole('checkbox', { name: 'Mark Milk as not bought' })).toBeVisible()

  await page.reload()
  await expect(page.getByRole('checkbox', { name: 'Mark Milk as not bought' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'apples 2 kg', exact: true })).toBeVisible()
})

test('app keeps working offline', async ({ page, context }) => {
  await page.goto('/')
  await createList(page, 'Offline list')
  await context.setOffline(true)
  await addItem(page, 'Bread')
  await expect(page.getByRole('button', { name: 'Bread', exact: true })).toBeVisible()
  await context.setOffline(false)
})

test('dark mode toggle switches theme and is remembered', async ({ page }) => {
  await page.emulateMedia({ colorScheme: 'light' })
  await page.goto('/')
  await expect(page.locator('html')).not.toHaveClass(/dark/)
  await page.getByRole('button', { name: 'Switch to dark mode' }).click()
  await expect(page.locator('html')).toHaveClass(/dark/)
  await page.reload()
  await expect(page.locator('html')).toHaveClass(/dark/)
  await page.getByRole('button', { name: 'Switch to light mode' }).click()
  await expect(page.locator('html')).not.toHaveClass(/dark/)
})
