import { Cloud, CloudAlert, CloudOff, CloudUpload, HardDrive, LoaderCircle, LogIn } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { useStore } from '@/lib/store'
import { syncEngine, syncStatus } from '@/sync/engine'
import { Button } from '@/components/ui/button'
import { Tooltip, TooltipContent, TooltipTrigger } from '@/components/ui/tooltip'
import { cn } from '@/lib/utils'

/** Always tells the user whether changes are stored locally and whether they reached the server. */
export function SyncIndicator({ className, showLabel = false }: { className?: string; showLabel?: boolean }) {
  const { t } = useTranslation()
  const s = useStore(syncStatus)
  const map = {
    'local-only': { Icon: HardDrive, cls: 'text-muted-foreground', label: t('sync.localOnly') },
    'signed-out': { Icon: LogIn, cls: 'text-amber-600 dark:text-amber-400', label: t('sync.signedOut') },
    synced: { Icon: Cloud, cls: 'text-emerald-600 dark:text-emerald-400', label: t('sync.synced') },
    syncing: { Icon: LoaderCircle, cls: 'text-sky-600 animate-spin', label: t('sync.syncing') },
    pending: { Icon: CloudUpload, cls: 'text-amber-600 dark:text-amber-400', label: t('sync.pending', { count: s.pendingCount }) },
    offline: { Icon: CloudOff, cls: 'text-muted-foreground', label: s.pendingCount > 0 ? t('sync.offlinePending', { count: s.pendingCount }) : t('sync.offline') },
    error: { Icon: CloudAlert, cls: 'text-destructive', label: t('sync.failed') },
  } as const
  const { Icon, cls, label } = map[s.state]
  return (
    <Tooltip>
      <TooltipTrigger asChild>
        <Button
          variant="ghost"
          size={showLabel ? 'sm' : 'icon'}
          className={cn('rounded-full', className)}
          aria-label={label}
          data-testid="sync-indicator"
          data-state={s.state}
          onClick={() => syncEngine.request({ discover: true, immediate: true })}
        >
          <Icon className={cn('size-5', cls)} />
          {showLabel && <span className="text-xs">{label}</span>}
        </Button>
      </TooltipTrigger>
      <TooltipContent>{label}</TooltipContent>
    </Tooltip>
  )
}
