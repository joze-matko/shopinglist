import { useEffect } from 'react'
import { useTranslation } from 'react-i18next'
import { toast } from 'sonner'
import { useStore } from '@/lib/store'
import { syncStatus } from '@/sync/engine'

/** Tells the user (once) when the server refused some of their offline changes. */
export function RejectedOpsNotice() {
  const { t } = useTranslation()
  const { rejected } = useStore(syncStatus)
  useEffect(() => {
    if (rejected.length === 0) return
    const reason = rejected[0]!.status
    toast.warning(t('sync.rejected', { count: rejected.length }), { description: t(`sync.rejectedReason.${reason}`, t('sync.rejectedReason.rejected')) })
    syncStatus.set((s) => ({ ...s, rejected: [] }))
  }, [rejected, t])
  return null
}
