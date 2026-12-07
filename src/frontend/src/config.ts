/**
 * Build-time configuration (Vite env). Only public values belong here — never secrets.
 *  VITE_API_BASE_URL   Absolute URL of the Function App (e.g. https://api.example.com). Empty = same origin
 *                      (local development uses the Vite proxy to http://localhost:7071).
 *  VITE_GOOGLE_CLIENT_ID  Google OAuth web client id (public).
 *  VITE_DEV_AUTH       "true" shows the development sign-in form. The server additionally refuses
 *                      dev sign-in unless it runs in Development against the storage emulator.
 */
export const config = {
  apiBaseUrl: (import.meta.env.VITE_API_BASE_URL as string | undefined)?.replace(/\/$/, '') ?? '',
  googleClientId: (import.meta.env.VITE_GOOGLE_CLIENT_ID as string | undefined) ?? '',
  devAuth: import.meta.env.VITE_DEV_AUTH === 'true' && import.meta.env.DEV,
  vapidPublicKey: (import.meta.env.VITE_VAPID_PUBLIC_KEY as string | undefined) ?? '',
  /** Whether a backend is configured at all. Without one the app runs in local-only mode. */
  get backendEnabled(): boolean {
    return import.meta.env.VITE_BACKEND !== 'off'
  },
}

/** Client-side synchronization tuning. Values can be overridden by server configuration. */
export const syncConfig = {
  debounceMs: 1500,
  activeListPollMs: 20_000,
  dashboardPollMs: 90_000,
  maxBackoffMs: 5 * 60_000,
  batchSize: 50,
  /** Operations older than this are not replayed (matches server idempotency retention). */
  maxOperationAgeDays: 30,
}
