/// <reference types="vite/client" />
/// <reference types="vite-plugin-pwa/react" />

declare const __APP_VERSION__: string

interface ImportMetaEnv {
  readonly VITE_API_BASE_URL?: string
  readonly VITE_GOOGLE_CLIENT_ID?: string
  readonly VITE_DEV_AUTH?: string
  readonly VITE_VAPID_PUBLIC_KEY?: string
  readonly VITE_BACKEND?: string
}
