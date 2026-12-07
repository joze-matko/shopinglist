import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { BellOff, BellRing } from 'lucide-react'
import { toast } from 'sonner'
import { PageHeader } from '@/components/common/PageHeader'
import { EmptyState } from '@/components/common/EmptyState'
import { Button } from '@/components/ui/button'
import { Switch } from '@/components/ui/switch'
import { Skeleton } from '@/components/ui/skeleton'
import { api, type NotificationSettingsDto } from '@/sync/endpoints'
import { authStore } from '@/auth/session'
import { useStore } from '@/lib/store'
import { useLists } from '@/hooks/useData'
import { platform } from '@/platform'
import { disablePush, enablePush, isPushActive } from './push'

const TOGGLES = ['itemsAdded', 'listChanged', 'tripCompleted', 'invitations', 'household'] as const

export function NotificationSettingsPage() {
  const { t } = useTranslation()
  const auth = useStore(authStore)
  const qc = useQueryClient()
  const lists = (useLists() ?? []).filter((l) => l.serverVersion > 0 && !l.isArchived)
  const [deviceActive, setDeviceActive] = useState<boolean | null>(null)
  const signedIn = auth.status === 'signed-in'
  const prefs = useQuery({ queryKey: ['preferences'], queryFn: api.preferences, enabled: signedIn })
  const save = useMutation({
    mutationFn: (n: NotificationSettingsDto) => api.updatePreferences({ notifications: n }),
    onSuccess: (p) => qc.setQueryData(['preferences'], p),
    onError: () => toast.error(t('errors.generic')),
  })

  useEffect(() => {
    void isPushActive().then(setDeviceActive)
  }, [])

  if (!signedIn) return (<><PageHeader title={t('notifications.title')} back="/settings" /><EmptyState icon={<BellOff />} title={t('notifications.signInRequired')} /></>)

  const n = prefs.data?.notifications
  const update = (patch: Partial<NotificationSettingsDto>) => n && save.mutate({ ...n, ...patch })
  const info = platform.device()

  const toggleDevice = async () => {
    if (deviceActive) {
      await disablePush()
      setDeviceActive(false)
      return
    }
    const r = await enablePush()
    if (r === 'enabled') {
      setDeviceActive(true)
      toast.success(t('notifications.enabled'))
    } else toast.error(t(`notifications.result.${r}`))
  }

  return (
    <>
      <PageHeader title={t('notifications.title')} back="/settings" />
      <div className="mx-auto grid max-w-2xl gap-4 px-4 py-4">
        <div className="flex items-center gap-3 rounded-2xl border bg-card p-4">
          <BellRing className="size-6 text-primary" />
          <div className="flex-1">
            <div className="font-medium">{t('notifications.thisDevice')}</div>
            <div className="text-sm text-muted-foreground">{deviceActive ? t('notifications.deviceOn') : t('notifications.deviceOff')}</div>
          </div>
          <Button variant={deviceActive ? 'outline' : 'default'} onClick={toggleDevice} disabled={deviceActive === null}>{deviceActive ? t('notifications.disable') : t('notifications.enable')}</Button>
        </div>
        {info.isIos && !info.isStandalone && <p className="rounded-xl bg-muted p-3 text-sm text-muted-foreground">{t('notifications.iosHint')}</p>}

        {!n ? <Skeleton className="h-60 rounded-2xl" /> : (
          <>
            <div className="divide-y rounded-2xl border bg-card">
              <Row label={t('notifications.all')} checked={n.enabled} onChange={(v) => update({ enabled: v })} />
              {TOGGLES.map((k) => <Row key={k} label={t(`notifications.types.${k}`)} checked={n[k]} disabled={!n.enabled} onChange={(v) => update({ [k]: v })} />)}
            </div>
            {lists.length > 0 && (
              <>
                <h2 className="mt-2 text-sm font-medium text-muted-foreground">{t('notifications.perList')}</h2>
                <div className="divide-y rounded-2xl border bg-card">
                  {lists.map((l) => (
                    <Row key={l.id} label={l.name} checked={!n.mutedLists.includes(l.id)} disabled={!n.enabled} onChange={(v) => update({ mutedLists: v ? n.mutedLists.filter((x) => x !== l.id) : [...n.mutedLists, l.id] })} />
                  ))}
                </div>
              </>
            )}
          </>
        )}
      </div>
    </>
  )
}

function Row({ label, checked, onChange, disabled }: { label: string; checked: boolean; onChange: (v: boolean) => void; disabled?: boolean }) {
  return (
    <label className="flex min-h-13 items-center gap-3 px-4 py-2">
      <span className="flex-1 text-sm">{label}</span>
      <Switch checked={checked} onCheckedChange={onChange} disabled={disabled} />
    </label>
  )
}
