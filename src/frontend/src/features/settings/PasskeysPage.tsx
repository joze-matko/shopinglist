import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Cloud, KeyRound, LoaderCircle, Plus, Trash2 } from 'lucide-react'
import { toast } from 'sonner'
import { browserSupportsWebAuthn } from '@simplewebauthn/browser'
import { PageHeader } from '@/components/common/PageHeader'
import { ConfirmDialog } from '@/components/common/ConfirmDialog'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { AuthError, createPasskey } from '@/auth/session'
import { api, type PasskeyDto } from '@/sync/endpoints'
import { ApiError } from '@/sync/api'
import { formatDate } from '@/lib/format'
import { currentLocale } from '@/i18n'

/** The signed-in user's passkeys: add one (e.g. alongside Google) or remove old devices. */
export function PasskeysPage() {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const locale = currentLocale()
  const [removing, setRemoving] = useState<PasskeyDto | null>(null)
  const supported = browserSupportsWebAuthn()
  const list = useQuery({ queryKey: ['passkeys'], queryFn: api.passkeys })

  const fail = (e: unknown) => {
    const code = e instanceof ApiError || e instanceof AuthError ? e.code : 'generic'
    if (code !== 'passkey_cancelled') toast.error(t(`errors.${code}`, t('errors.generic')))
  }
  const add = useMutation({
    mutationFn: () => createPasskey(api.passkeyOptions, api.addPasskey),
    onSuccess: () => {
      toast.success(t('passkeys.added'))
      void qc.invalidateQueries({ queryKey: ['passkeys'] })
    },
    onError: fail,
  })
  const remove = useMutation({
    mutationFn: (id: string) => api.deletePasskey(id),
    onSuccess: () => {
      toast.success(t('passkeys.removed'))
      void qc.invalidateQueries({ queryKey: ['passkeys'] })
    },
    onError: fail,
  })

  return (
    <>
      <PageHeader title={t('passkeys.title')} back="/settings" />
      <div className="mx-auto grid max-w-2xl gap-5 px-4 py-4">
        <p className="px-1 text-[15px] text-muted-foreground">{t('passkeys.description')}</p>

        {list.isLoading ? (
          <Skeleton className="h-32 rounded-[20px]" />
        ) : (
          <div className="ios-group [--ios-inset:62px]">
            {list.data?.map((p) => (
              <div key={p.id} className="flex min-h-[64px] items-center gap-3.5 py-2.5 pr-2 pl-4" data-testid="passkey-row">
                <span className="bg-brand flex size-[32px] shrink-0 items-center justify-center rounded-[10px] text-white shadow-sm"><KeyRound className="size-[18px]" /></span>
                <div className="min-w-0 flex-1">
                  <div className="flex items-center gap-1.5 truncate text-[17px]">
                    {p.name ?? t('passkeys.unnamed')}
                    {p.synced && <span className="flex shrink-0 items-center gap-0.5 text-[12px] font-medium text-success"><Cloud className="size-3.5" />{t('passkeys.synced')}</span>}
                  </div>
                  <div className="truncate text-[13px] text-muted-foreground">
                    {t('passkeys.created', { date: formatDate(p.createdAt, locale) })}
                    {p.lastUsedAt && ` · ${t('passkeys.lastUsed', { date: formatDate(p.lastUsedAt, locale) })}`}
                  </div>
                </div>
                <Button variant="ghost" size="icon" className="rounded-full text-destructive" aria-label={t('passkeys.remove')} onClick={() => setRemoving(p)}>
                  <Trash2 className="size-5" />
                </Button>
              </div>
            ))}
            {list.data?.length === 0 && <p className="p-4 text-[15px] text-muted-foreground">{t('passkeys.empty')}</p>}
          </div>
        )}

        {supported ? (
          <Button size="lg" className="h-12 rounded-full text-base font-semibold" disabled={add.isPending} onClick={() => add.mutate()} data-testid="passkey-add">
            {add.isPending ? <LoaderCircle className="animate-spin" /> : <Plus />} {t('passkeys.add')}
          </Button>
        ) : (
          <p className="px-1 text-sm text-muted-foreground">{t('passkeys.unsupported')}</p>
        )}
      </div>
      <ConfirmDialog
        open={removing !== null}
        onOpenChange={(open) => !open && setRemoving(null)}
        title={t('passkeys.removeTitle')}
        description={t('passkeys.removeDescription')}
        confirmLabel={t('passkeys.remove')}
        destructive
        onConfirm={() => removing && remove.mutate(removing.id)}
      />
    </>
  )
}
