/**
 * Platform abstractions. Business logic depends only on these interfaces so the same code can run
 * as a PWA today and inside Capacitor (Android/iOS) later by swapping the implementations in
 * platform/index.ts. See docs/mobile-roadmap.md.
 */
export interface SharePlatform {
  /** Returns 'shared', 'copied' or 'failed'. */
  share(data: { title: string; text?: string; url: string }): Promise<'shared' | 'copied' | 'failed'>
}

export interface PushSubscriptionPayload {
  endpoint: string
  p256dh: string
  auth: string
}

export interface NotificationPlatform {
  isSupported(): boolean
  permission(): NotificationPermission | 'unsupported'
  /** Must be called from a user gesture. */
  requestPermission(): Promise<NotificationPermission | 'unsupported'>
  subscribe(vapidPublicKey: string): Promise<PushSubscriptionPayload | null>
  unsubscribe(): Promise<void>
}

export interface KeyValueStorage {
  get(key: string): string | null
  set(key: string, value: string): void
  remove(key: string): void
}

export interface DeviceInfo {
  platform: 'web' | 'android' | 'ios'
  isStandalone: boolean
  isIos: boolean
  isAndroid: boolean
}

export interface DeepLinks {
  listUrl(listId: string): string
  invitationUrl(token: string): string
}

export interface BarcodeScanner {
  isAvailable(): Promise<boolean>
  scan(): Promise<string | null>
}

export interface CameraPlatform {
  isAvailable(): Promise<boolean>
  takePhoto(): Promise<Blob | null>
}

export interface IdentityPlatform {
  /** Provider identifier understood by the backend (google, apple, microsoft). */
  readonly provider: 'google' | 'apple' | 'microsoft'
  isConfigured(): boolean
}
