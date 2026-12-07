import { test as base, expect, type Page } from '@playwright/test'

/** Forces English UI and a clean state for every page. */
export const test = base.extend({
  page: async ({ page }, use) => {
    await page.addInitScript(() => {
      if (!localStorage.getItem('sl.language')) localStorage.setItem('sl.language', 'en')
    })
    await use(page)
  },
})
export { expect }

export async function createList(page: Page, name: string): Promise<string> {
  await page.getByRole('button', { name: 'New list' }).first().click()
  await page.locator('#list-name').fill(name)
  await page.getByRole('button', { name: 'Create list' }).click()
  await expect(page).toHaveURL(/\/lists\/[a-z0-9-]+$/)
  return page.url().split('/lists/')[1]!
}

export async function addItem(page: Page, text: string): Promise<void> {
  const input = page.getByRole('textbox', { name: 'Add item' })
  await input.fill(text)
  await input.press('Enter')
}
