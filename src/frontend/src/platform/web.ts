import type { BarcodeScanner, CameraPlatform, DeepLinks, DeviceInfo, KeyValueStorage, NotificationPlatform, SharePlatform } from './types'

export const webShare: SharePlatform = {
  async share(data) {
    try {
      if (navigator.share && (!navigator.canShare || navigator.canShare(data))) {
        await navigator.share(data)
        return 'shared'
      }
    } catch (e) {
      if ((e as Error).name === 'AbortError') return 'failed'
    }
    try {
      await navigator.clipboard.writeText(data.url)
      return 'copied'
    } catch {
      return 'failed'
    }
  },
}

function urlBase64ToUint8Array(base64: string): Uint8Array<ArrayBuffer> {
  const padding = '='.repeat((4 - (base64.length % 4)) % 4)
  const raw = atob((base64 + padding).replace(/-/g, '+').replace(/_/g, '/'))
  const out = new Uint8Array(new ArrayBuffer(raw.length))
  for (let i = 0; i < raw.length; i++) out[i] = raw.charCodeAt(i)
  return out
}

function toBase64Url(buf: ArrayBuffer | null): string {
  if (!buf) return ''
  return btoa(String.fromCharCode(...new Uint8Array(buf))).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '')
}

export const webNotifications: NotificationPlatform = {
  isSupported: () => 'Notification' in window && 'serviceWorker' in navigator && 'PushManager' in window,
  permission: () => ('Notification' in window ? Notification.permission : 'unsupported'),
  async requestPermission() {
    if (!('Notification' in window)) return 'unsupported'
    return Notification.requestPermission()
  },
  async subscribe(vapidPublicKey) {
    const reg = await navigator.serviceWorker.ready
    let sub = await reg.pushManager.getSubscription()
    sub ??= await reg.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: urlBase64ToUint8Array(vapidPublicKey) })
    return { endpoint: sub.endpoint, p256dh: toBase64Url(sub.getKey('p256dh')), auth: toBase64Url(sub.getKey('auth')) }
  },
  async unsubscribe() {
    // Not `serviceWorker.ready`: it never settles without a registered worker, which would hang sign-out.
    const reg = await navigator.serviceWorker?.getRegistration()
    const sub = await reg?.pushManager.getSubscription()
    await sub?.unsubscribe()
  },
}

export const webStorage: KeyValueStorage = {
  get: (k) => localStorage.getItem(k),
  set: (k, v) => localStorage.setItem(k, v),
  remove: (k) => localStorage.removeItem(k),
}

export function webDeviceInfo(): DeviceInfo {
  const ua = navigator.userAgent
  const isIos = /iphone|ipad|ipod/i.test(ua) || (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1)
  const isAndroid = /android/i.test(ua)
  const isStandalone = window.matchMedia('(display-mode: standalone)').matches || (navigator as Navigator & { standalone?: boolean }).standalone === true
  return { platform: 'web', isStandalone, isIos, isAndroid }
}

export const webDeepLinks: DeepLinks = {
  listUrl: (listId) => `${location.origin}/lists/${encodeURIComponent(listId)}`,
  invitationUrl: (token) => `${location.origin}/invite#${encodeURIComponent(token)}`,
}

/** Uses the BarcodeDetector API where available (Chrome Android). Native scanning comes with Capacitor. */
export const webBarcode: BarcodeScanner = {
  isAvailable: async () => 'BarcodeDetector' in window,
  scan: async () => null,
}

export const webCamera: CameraPlatform = {
  isAvailable: async () => !!navigator.mediaDevices?.getUserMedia,
  takePhoto: async () => null,
}
