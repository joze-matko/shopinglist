import { config } from '@/config'
import { platform } from '@/platform'
import { api } from '@/sync/endpoints'
import { deviceId } from '@/sync/engine'

/** Enables Web Push on this device. Must be triggered by a user gesture (permission prompt). */
export async function enablePush(): Promise<'enabled' | 'denied' | 'unsupported' | 'not_configured'> {
  if (!platform.notifications.isSupported()) return 'unsupported'
  let vapid = config.vapidPublicKey
  if (!vapid) {
    try {
      vapid = (await api.publicConfig()).vapidPublicKey
    } catch {
      return 'not_configured'
    }
  }
  if (!vapid) return 'not_configured'
  const permission = await platform.notifications.requestPermission()
  if (permission !== 'granted') return permission === 'unsupported' ? 'unsupported' : 'denied'
  const sub = await platform.notifications.subscribe(vapid)
  if (!sub) return 'unsupported'
  const info = platform.device()
  await api.subscribePush({ deviceId: deviceId(), ...sub, platform: info.isIos ? 'ios-web' : info.isAndroid ? 'android-web' : 'web' })
  return 'enabled'
}

export async function disablePush(): Promise<void> {
  await platform.notifications.unsubscribe().catch(() => undefined)
  await api.unsubscribePush(deviceId()).catch(() => undefined)
}

export async function isPushActive(): Promise<boolean> {
  if (!platform.notifications.isSupported() || Notification.permission !== 'granted') return false
  const reg = await navigator.serviceWorker.getRegistration()
  return !!(await reg?.pushManager.getSubscription())
}
