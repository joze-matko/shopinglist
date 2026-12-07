import { useEffect } from 'react'
import { useTranslation } from 'react-i18next'
import { useRegisterSW } from 'virtual:pwa-register/react'
import { toast } from 'sonner'

/**
 * New versions are installed only when the user confirms. Pending offline changes are stored in
 * IndexedDB (not in memory or the service worker), so reloading for an update never loses them.
 */
export function UpdatePrompt() {
  const { t } = useTranslation()
  const { needRefresh: [needRefresh], updateServiceWorker } = useRegisterSW({
    onRegisteredSW(_url, reg) {
      // Check for updates hourly while the app is open (a single small request).
      if (reg) setInterval(() => void reg.update(), 60 * 60 * 1000)
    },
  })
  useEffect(() => {
    if (!needRefresh) return
    toast(t('pwa.updateAvailable'), { duration: Infinity, action: { label: t('pwa.reload'), onClick: () => void updateServiceWorker(true) } })
  }, [needRefresh, t, updateServiceWorker])
  return null
}
