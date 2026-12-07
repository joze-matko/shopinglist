import { request as playwrightRequest } from '@playwright/test'
import { addItem, createList, expect, test } from './fixtures'

// Requires Azurite + Functions host with development auth (npm run dev). Opt-in: E2E_BACKEND=1.
test.skip(process.env.E2E_BACKEND !== '1', 'backend e2e disabled (set E2E_BACKEND=1 with `npm run dev` running)')

const API = 'http://localhost:7071/api'
const headers = { 'X-Requested-With': 'shoppinglist', 'Content-Type': 'application/json' }

async function signIn(page: import('@playwright/test').Page, email: string, name: string) {
  await page.goto('/signin')
  await page.locator('#dev-email').fill(email)
  await page.locator('#dev-name').fill(name)
  await page.getByTestId('dev-signin').click()
  await expect(page).not.toHaveURL(/signin/)
  // Guest data import prompt may appear on first sign-in.
  const skip = page.getByRole('button', { name: 'Not now' })
  if (await skip.isVisible().catch(() => false)) await skip.click()
}

test('two users share a list and see each other’s changes', async ({ browser }) => {
  const run = Date.now().toString(36)
  const anaEmail = `ana-${run}@example.com`
  const ctxA = await browser.newContext()
  const ctxB = await browser.newContext()
  const a = await ctxA.newPage()
  const b = await ctxB.newPage()
  for (const p of [a, b]) await p.addInitScript(() => localStorage.setItem('sl.language', 'en'))

  // Registration may be in Allowlist mode locally: sign in through the API as the bootstrap admin to open it.
  const api = await playwrightRequest.newContext()
  const admin = await (await api.post(`${API}/auth/dev`, { headers, data: { email: 'ana@example.com', displayName: 'Admin' } })).json()
  await api.patch(`${API}/manage/configuration`, { headers: { ...headers, Authorization: `Bearer ${admin.accessToken}` }, data: { registrationMode: 'Public' } })

  await signIn(a, anaEmail, 'Ana')
  await signIn(b, `bor-${run}@example.com`, 'Bor')

  const listId = await createList(a, `Shared ${run}`)
  await addItem(a, 'Milk')

  // Ana creates an invitation (same account via the API, as the UI share sheet would).
  const anaApi = await (await api.post(`${API}/auth/dev`, { headers, data: { email: anaEmail, displayName: 'Ana' } })).json()
  // Wait until Ana's device has pushed the list and its item, so Bor's first snapshot contains it.
  await expect.poll(async () => {
    const r = await api.get(`${API}/lists/${listId}/changes?since=0`, { headers: { Authorization: `Bearer ${anaApi.accessToken}` } })
    return r.ok() ? ((await r.json()).items ?? []).map((i: { name: string }) => i.name) : []
  }, { timeout: 20_000 }).toContain('Milk')
  const inv = await (await api.post(`${API}/lists/${listId}/invitations`, { headers: { ...headers, Authorization: `Bearer ${anaApi.accessToken}` }, data: { role: 'editor', recipientEmail: null } })).json()

  await b.goto(`/invite#${encodeURIComponent(inv.token)}`)
  await b.getByRole('button', { name: 'Accept' }).click()
  await expect(b).toHaveURL(new RegExp(`/lists/${listId}`), { timeout: 20_000 })
  await expect(b.getByRole('button', { name: 'Milk', exact: true })).toBeVisible({ timeout: 20_000 })

  // Bor adds an item; Ana sees it (debounced push + active-list polling).
  await addItem(b, 'Eggs')
  await a.reload()
  await expect(a.getByRole('button', { name: 'Eggs', exact: true })).toBeVisible({ timeout: 40_000 })

  await ctxA.close()
  await ctxB.close()
  await api.dispose()
})
