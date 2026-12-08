import { request as playwrightRequest, type BrowserContext, type Page } from '@playwright/test'
import { expect, test } from './fixtures'

// Real browser WebAuthn against the real API: Chromium's virtual authenticator stands in for Face ID.
// Requires Azurite + Functions host with development auth (npm run dev). Opt-in: E2E_BACKEND=1.
test.skip(process.env.E2E_BACKEND !== '1', 'backend e2e disabled (set E2E_BACKEND=1 with `npm run dev` running)')

const API = 'http://localhost:7071/api'
const headers = { 'X-Requested-With': 'shoppinglist', 'Content-Type': 'application/json' }

async function withAuthenticator(ctx: BrowserContext): Promise<Page> {
  const page = await ctx.newPage()
  await page.addInitScript(() => localStorage.setItem('sl.language', 'en'))
  const cdp = await ctx.newCDPSession(page)
  await cdp.send('WebAuthn.enable')
  await cdp.send('WebAuthn.addVirtualAuthenticator', {
    options: { protocol: 'ctap2', transport: 'internal', hasResidentKey: true, hasUserVerification: true, isUserVerified: true, automaticPresenceSimulation: true },
  })
  return page
}

async function skipImport(page: Page) {
  const skip = page.getByRole('button', { name: 'Not now' })
  if (await skip.isVisible({ timeout: 3_000 }).catch(() => false)) await skip.click()
}

async function signOut(page: Page) {
  await page.goto('/settings')
  await page.getByRole('button', { name: 'Sign out' }).click()
  await page.getByRole('alertdialog').getByRole('button', { name: 'Sign out' }).click()
  await expect(page).toHaveURL(/\/$/)
  await page.goto('/settings')
  await expect(page.getByText('Not signed in')).toBeVisible()
}

test('a person without Google creates an account from a setup link and signs in with the passkey', async ({ browser }) => {
  const email = `pk-${Date.now().toString(36)}@example.com`
  const api = await playwrightRequest.newContext()
  const admin = await (await api.post(`${API}/auth/dev`, { headers, data: { email: 'ana@example.com', displayName: 'Admin' } })).json()
  const auth = { ...headers, Authorization: `Bearer ${admin.accessToken}` }
  const entry = await (await api.post(`${API}/manage/allowlist`, { headers: auth, data: { email } })).json()
  const link = await (await api.post(`${API}/manage/allowlist/${entry.id}/passkey-link`, { headers: auth })).json()

  const ctx = await browser.newContext()
  const page = await withAuthenticator(ctx)
  await page.goto(`/passkey-setup#${encodeURIComponent(link.token)}`)
  await expect(page.getByText(email)).toBeVisible()
  await page.getByLabel('Your name').fill('Mira')
  await page.getByTestId('passkey-create').click()
  await skipImport(page)
  await expect(page).toHaveURL(/\/$/)

  await page.goto('/settings')
  await expect(page.getByText('Mira')).toBeVisible()
  await page.goto('/settings/passkeys')
  await expect(page.getByTestId('passkey-row')).toHaveCount(1)

  // The link is single use.
  await page.goto(`/passkey-setup#${encodeURIComponent(link.token)}`)
  await expect(page.getByRole('alert')).toContainText('invalid, already used or expired')

  await signOut(page)
  await page.goto('/signin')
  await page.getByTestId('passkey-signin').click()
  await skipImport(page)
  await expect(page).not.toHaveURL(/signin/)
  await page.goto('/settings')
  await expect(page.getByText(email)).toBeVisible()
  await ctx.close()
})

test('a signed-in user adds a passkey in Settings and can then sign in with it', async ({ browser }) => {
  const email = `pk-add-${Date.now().toString(36)}@example.com`
  const api = await playwrightRequest.newContext()
  const admin = await (await api.post(`${API}/auth/dev`, { headers, data: { email: 'ana@example.com', displayName: 'Admin' } })).json()
  await api.patch(`${API}/manage/configuration`, { headers: { ...headers, Authorization: `Bearer ${admin.accessToken}` }, data: { registrationMode: 'Public' } })

  const ctx = await browser.newContext()
  const page = await withAuthenticator(ctx)
  await page.goto('/signin')
  await page.locator('#dev-email').fill(email)
  await page.locator('#dev-name').fill('Gal')
  await page.getByTestId('dev-signin').click()
  await skipImport(page)
  await expect(page).not.toHaveURL(/signin/)

  await page.goto('/settings/passkeys')
  await expect(page.getByText('You have no passkeys yet.')).toBeVisible()
  await page.getByTestId('passkey-add').click()
  await expect(page.getByTestId('passkey-row')).toHaveCount(1)

  await signOut(page)
  await page.goto('/signin')
  await page.getByTestId('passkey-signin').click()
  await skipImport(page)
  await expect(page).not.toHaveURL(/signin/)
  await page.goto('/settings')
  await expect(page.getByText(email)).toBeVisible()
  await ctx.close()
})
