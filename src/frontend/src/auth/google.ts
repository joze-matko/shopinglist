import { config } from '@/config'

/* Minimal typings for Google Identity Services (https://developers.google.com/identity/gsi/web). */
interface GsiCredentialResponse { credential: string }
interface GsiButtonOptions { theme?: string; size?: string; shape?: string; text?: string; width?: number; locale?: string }
interface GsiId {
  initialize(o: { client_id: string; callback: (r: GsiCredentialResponse) => void; auto_select?: boolean; use_fedcm_for_prompt?: boolean; itp_support?: boolean; ux_mode?: 'popup' | 'redirect' }): void
  renderButton(el: HTMLElement, o: GsiButtonOptions): void
  prompt(): void
  disableAutoSelect(): void
}
declare global {
  interface Window { google?: { accounts: { id: GsiId } } }
}

let loading: Promise<GsiId> | null = null

/** Loads the Google Identity Services script on demand (only on the sign-in screen). */
export function loadGoogleIdentity(): Promise<GsiId> {
  loading ??= new Promise((resolve, reject) => {
    if (window.google?.accounts) return resolve(window.google.accounts.id)
    const s = document.createElement('script')
    s.src = 'https://accounts.google.com/gsi/client'
    s.async = true
    s.onload = () => (window.google?.accounts ? resolve(window.google.accounts.id) : reject(new Error('gsi_unavailable')))
    s.onerror = () => {
      loading = null
      reject(new Error('gsi_unavailable'))
    }
    document.head.appendChild(s)
  })
  return loading
}

export async function renderGoogleButton(el: HTMLElement, locale: string, onCredential: (idToken: string) => void): Promise<void> {
  const gsi = await loadGoogleIdentity()
  gsi.initialize({ client_id: config.googleClientId, callback: (r) => onCredential(r.credential), auto_select: true, use_fedcm_for_prompt: true, itp_support: true, ux_mode: 'popup' })
  gsi.renderButton(el, { theme: 'outline', size: 'large', shape: 'pill', text: 'continue_with', width: Math.min(360, el.clientWidth || 320), locale })
  // One Tap / FedCM silently restores a session for returning users (helps where third-party
  // cookies are blocked and the refresh cookie is unavailable, e.g. Safari without a custom domain).
  gsi.prompt()
}

export async function disableGoogleAutoSelect(): Promise<void> {
  if (window.google?.accounts) window.google.accounts.id.disableAutoSelect()
}
