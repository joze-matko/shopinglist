// Single switch point for platform implementations (web today, Capacitor later).
import { webBarcode, webCamera, webDeepLinks, webDeviceInfo, webNotifications, webShare, webStorage } from './web'

export const platform = {
  share: webShare,
  notifications: webNotifications,
  storage: webStorage,
  device: webDeviceInfo,
  deepLinks: webDeepLinks,
  barcode: webBarcode,
  camera: webCamera,
}

export type * from './types'
