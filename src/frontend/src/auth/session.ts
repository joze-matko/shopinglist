import { startAuthentication, startRegistration, type PublicKeyCredentialCreationOptionsJSON, type PublicKeyCredentialRequestOptionsJSON } from '@simplewebauthn/browser'
import { config } from '@/config'
import { createStore } from '@/lib/store'
import { GUEST_ACCOUNT, deleteAccountDatabase, openAccountDatabase } from '@/data/db'

export interface AccountInfo {
  userId: string
  displayName: string
  email: string
  isAdmin: boolean
  preferredLanguage: string | null
}

/** restoring: an account is remembered but the server session has not been confirmed yet (startup/offline). */
export type SessionStatus = 'guest' | 'restoring' | 'signed-in' | 'expired'

interface AuthState {
  account: AccountInfo | null
  status: SessionStatus
}

/** Non-sensitive account descriptor; remembered so the app can open the right local database offline. */
const ACCOUNT_KEY = 'sl.account'

export const authStore = createStore<AuthState>({ account: null, status: 'guest' })

// Access token is kept in memory only (never in LocalStorage). The long-lived refresh token is an
// HttpOnly cookie scoped to /api/auth that JavaScript cannot read.
let accessToken: string | null = null
let accessTokenExpiresAt = 0
let refreshInFlight: Promise<boolean> | null = null

export function currentUserId(): string | null {
  return authStore.get().account?.userId ?? null
}

export function isSyncEnabled(): boolean {
  return authStore.get().account !== null && config.backendEnabled
}

export function initAuth(): void {
  const raw = localStorage.getItem(ACCOUNT_KEY)
  let account: AccountInfo | null = null
  if (raw) {
    try {
      account = JSON.parse(raw) as AccountInfo
    } catch {
      localStorage.removeItem(ACCOUNT_KEY)
    }
  }
  openAccountDatabase(account?.userId ?? GUEST_ACCOUNT)
  // Until the refresh succeeds the user works offline against their own local data.
  authStore.set({ account, status: account ? 'restoring' : 'guest' })
  if (account) void refreshSession()
}

interface SessionResponse {
  accessToken: string
  expiresIn: number
  user: AccountInfo
}

async function authRequest(path: string, body?: unknown): Promise<Response> {
  return fetch(`${config.apiBaseUrl}/api/auth/${path}`, {
    method: 'POST',
    credentials: 'include',
    headers: { 'Content-Type': 'application/json', 'X-Requested-With': 'shoppinglist' },
    body: body === undefined ? undefined : JSON.stringify(body),
  })
}

function applySession(s: SessionResponse): void {
  accessToken = s.accessToken
  accessTokenExpiresAt = Date.now() + s.expiresIn * 1000
  localStorage.setItem(ACCOUNT_KEY, JSON.stringify(s.user))
  openAccountDatabase(s.user.userId)
  authStore.set({ account: s.user, status: 'signed-in' })
}

export class AuthError extends Error {
  readonly code: string
  constructor(code: string, message?: string) {
    super(message ?? code)
    this.code = code
  }
}

async function readError(res: Response): Promise<AuthError> {
  try {
    const j = (await res.json()) as { code?: string; message?: string }
    return new AuthError(j.code ?? `http_${res.status}`, j.message)
  } catch {
    return new AuthError(`http_${res.status}`)
  }
}

export async function signInWithGoogleCredential(idToken: string, invitationToken?: string): Promise<AccountInfo> {
  const res = await authRequest('google', { idToken, invitationToken })
  if (!res.ok) throw await readError(res)
  const s = (await res.json()) as SessionResponse
  await switchAccount(s)
  return s.user
}

export async function signInDev(email: string, displayName: string): Promise<AccountInfo> {
  const res = await authRequest('dev', { email, displayName })
  if (!res.ok) throw await readError(res)
  const s = (await res.json()) as SessionResponse
  await switchAccount(s)
  return s.user
}

// ---------------------------------------------------------------- passkeys

interface PasskeyOptions<T> {
  challengeId: string
  options: T
}

/** Runs a WebAuthn ceremony; the user dismissing the system sheet becomes AuthError('passkey_cancelled'). */
async function ceremony<T>(run: () => Promise<T>): Promise<T> {
  try {
    return await run()
  } catch (e) {
    const name = (e as { name?: string; cause?: { name?: string } }).cause?.name ?? (e as { name?: string }).name
    if (name === 'NotAllowedError' || name === 'AbortError') throw new AuthError('passkey_cancelled')
    if (name === 'SecurityError') throw new AuthError('origin_not_allowed')
    if (name === 'InvalidStateError') throw new AuthError('passkey_exists') // already registered on this device
    throw new AuthError('invalid_passkey')
  }
}

async function postJson<T>(path: string, body?: unknown): Promise<T> {
  const res = await authRequest(path, body)
  if (!res.ok) throw await readError(res)
  return (await res.json()) as T
}

/** Short, non-identifying label for a new passkey so the user can tell them apart in Settings. */
export function deviceLabel(): string {
  const ua = navigator.userAgent
  if (/iPhone/.test(ua)) return 'iPhone'
  if (/iPad/.test(ua) || (/Macintosh/.test(ua) && navigator.maxTouchPoints > 1)) return 'iPad'
  if (/Android/.test(ua)) return 'Android'
  if (/Macintosh/.test(ua)) return 'Mac'
  if (/Windows/.test(ua)) return 'Windows'
  if (/CrOS/.test(ua)) return 'ChromeOS'
  if (/Linux/.test(ua)) return 'Linux'
  return ''
}

/** Sign-in with a discoverable passkey: the device offers this site's passkeys, no username needed. */
export async function signInWithPasskey(): Promise<AccountInfo> {
  const begin = await postJson<PasskeyOptions<PublicKeyCredentialRequestOptionsJSON>>('passkey/options')
  const credential = await ceremony(() => startAuthentication({ optionsJSON: begin.options }))
  const s = await postJson<SessionResponse>('passkey', { challengeId: begin.challengeId, credential })
  await switchAccount(s)
  return s.user
}

/** Which account an administrator's setup link is for. */
export function checkPasskeySetup(token: string): Promise<{ email: string }> {
  return postJson('passkey/setup/check', { token })
}

/** Creates the account of an administrator's setup link with a new passkey and signs in. */
export async function signUpWithPasskey(token: string, displayName: string): Promise<AccountInfo> {
  const begin = await postJson<PasskeyOptions<PublicKeyCredentialCreationOptionsJSON>>('passkey/setup/options', { token, displayName })
  const credential = await ceremony(() => startRegistration({ optionsJSON: begin.options }))
  const s = await postJson<SessionResponse>('passkey/setup', { challengeId: begin.challengeId, credential, deviceName: deviceLabel() })
  await switchAccount(s)
  return s.user
}

/** Registers a passkey for the signed-in user; the API calls are passed in to keep this module free of the sync layer. */
export async function createPasskey<T>(
  begin: () => Promise<PasskeyOptions<PublicKeyCredentialCreationOptionsJSON>>,
  complete: (body: { challengeId: string; credential: unknown; deviceName: string }) => Promise<T>,
): Promise<T> {
  const options = await begin()
  const credential = await ceremony(() => startRegistration({ optionsJSON: options.options }))
  return complete({ challengeId: options.challengeId, credential, deviceName: deviceLabel() })
}

async function switchAccount(s: SessionResponse): Promise<void> {
  const previous = authStore.get().account
  if (previous && previous.userId !== s.user.userId) {
    // A different user signed in on this device: never leave the previous user's data reachable
    // from the new session. Their database stays on disk only until they sign out explicitly.
    accessToken = null
  }
  applySession(s)
}

/** Renews the access token using the HttpOnly refresh cookie. Single-flight. */
export function refreshSession(): Promise<boolean> {
  if (!config.backendEnabled) return Promise.resolve(false)
  refreshInFlight ??= (async () => {
    try {
      const res = await authRequest('refresh')
      if (res.ok) {
        applySession((await res.json()) as SessionResponse)
        return true
      }
      if (res.status === 401 || res.status === 403) {
        accessToken = null
        authStore.set((s) => ({ ...s, status: s.account ? 'expired' : 'guest' }))
      }
      return false
    } catch {
      return false // offline or backend unreachable: keep working locally
    } finally {
      refreshInFlight = null
    }
  })()
  return refreshInFlight
}

export async function getAccessToken(): Promise<string | null> {
  if (accessToken && Date.now() < accessTokenExpiresAt - 60_000) return accessToken
  if (!authStore.get().account) return null
  return (await refreshSession()) ? accessToken : null
}

export function markSessionExpired(): void {
  accessToken = null
  authStore.set((s) => ({ ...s, status: s.account ? 'expired' : 'guest' }))
}

/** Signs out and removes the account's local data from this device. */
export async function signOut(): Promise<void> {
  const account = authStore.get().account
  try {
    await authRequest('logout')
  } catch {
    // Offline: the server session expires on its own; local data is removed regardless.
  }
  accessToken = null
  localStorage.removeItem(ACCOUNT_KEY)
  if (account) await deleteAccountDatabase(account.userId)
  openAccountDatabase(GUEST_ACCOUNT)
  authStore.set({ account: null, status: 'guest' })
}

/** Called after the server confirms account deletion. */
export async function forgetAccountLocally(): Promise<void> {
  const account = authStore.get().account
  accessToken = null
  localStorage.removeItem(ACCOUNT_KEY)
  if (account) await deleteAccountDatabase(account.userId)
  openAccountDatabase(GUEST_ACCOUNT)
  authStore.set({ account: null, status: 'guest' })
}
