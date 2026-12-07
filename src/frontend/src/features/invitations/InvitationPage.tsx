import { useEffect, useState } from 'react'
import { useNavigate } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useQuery } from '@tanstack/react-query'
import { Home, ListChecks, LoaderCircle, MailX } from 'lucide-react'
import { toast } from 'sonner'
import { Button } from '@/components/ui/button'
import { EmptyState } from '@/components/common/EmptyState'
import { PageHeader } from '@/components/common/PageHeader'
import { api } from '@/sync/endpoints'
import { ApiError } from '@/sync/api'
import { syncEngine } from '@/sync/engine'
import { authStore } from '@/auth/session'
import { useStore } from '@/lib/store'
import { refreshHouseholds } from '@/features/households/householdSync'
import { formatDate } from '@/lib/format'
import { currentLocale } from '@/i18n'

export const INVITE_TOKEN_KEY = 'sl.pendingInvite'

/**
 * Deep link target: /invite#<token>. The token travels in the URL fragment so it is never sent to
 * the static host (no server logs, no Referer leakage).
 */
export function InvitationPage() {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const auth = useStore(authStore)
  const [token] = useState(() => decodeURIComponent(window.location.hash.slice(1)) || sessionStorage.getItem(INVITE_TOKEN_KEY) || '')
  const [busy, setBusy] = useState(false)

  useEffect(() => {
    if (token) sessionStorage.setItem(INVITE_TOKEN_KEY, token)
    if (window.location.hash) history.replaceState(null, '', '/invite')
  }, [token])

  const signedIn = auth.status === 'signed-in'
  const preview = useQuery({ queryKey: ['invite', token], queryFn: () => api.previewInvitation(token), enabled: signedIn && !!token, retry: false })

  if (!token) return <EmptyState icon={<MailX />} title={t('invitations.invalid')} action={<Button onClick={() => navigate('/')}>{t('common.backHome')}</Button>} />

  if (!signedIn) {
    return (
      <>
        <PageHeader title={t('invitations.title')} />
        <EmptyState icon={<ListChecks />} title={t('invitations.signInFirst')} description={t('invitations.signInFirstDescription')} action={<Button size="lg" onClick={() => navigate('/signin?next=/invite')}>{t('auth.signIn')}</Button>} />
      </>
    )
  }

  const respond = async (accept: boolean) => {
    setBusy(true)
    try {
      if (accept) {
        const r = await api.acceptInvitation({ token })
        sessionStorage.removeItem(INVITE_TOKEN_KEY)
        toast.success(t('invitations.accepted'))
        await refreshHouseholds()
        syncEngine.request({ discover: true, immediate: true })
        navigate(r.kind === 'list' ? `/lists/${r.targetId}` : '/settings/households')
      } else {
        await api.rejectInvitation({ token })
        sessionStorage.removeItem(INVITE_TOKEN_KEY)
        navigate('/')
      }
    } catch (e) {
      toast.error(t(`errors.${e instanceof ApiError ? e.code : 'generic'}`, t('errors.generic')))
    } finally {
      setBusy(false)
    }
  }

  return (
    <>
      <PageHeader title={t('invitations.title')} back="/" />
      <div className="mx-auto max-w-md px-4 py-8">
        {preview.isLoading && <div className="flex justify-center py-16"><LoaderCircle className="size-8 animate-spin text-muted-foreground" /></div>}
        {preview.isError && <EmptyState icon={<MailX />} title={t('invitations.invalid')} description={t(`errors.${preview.error instanceof ApiError ? preview.error.code : 'generic'}`, t('errors.generic'))} />}
        {preview.data && (
          preview.data.status !== 'pending' ? (
            <EmptyState icon={<MailX />} title={t(`invitations.status.${preview.data.status}`)} action={<Button onClick={() => navigate('/')}>{t('common.backHome')}</Button>} />
          ) : (
            <div className="flex flex-col items-center gap-4 rounded-3xl border bg-card p-6 text-center shadow-sm">
              <div className="flex size-16 items-center justify-center rounded-3xl bg-primary/10 text-primary">{preview.data.kind === 'list' ? <ListChecks className="size-8" /> : <Home className="size-8" />}</div>
              <div>
                <p className="text-sm text-muted-foreground">{t(preview.data.kind === 'list' ? 'invitations.fromList' : 'invitations.fromHousehold', { name: preview.data.invitedByName })}</p>
                <p className="mt-1 text-xl font-semibold">{preview.data.targetName}</p>
                <p className="mt-1 text-xs text-muted-foreground">{t(`roles.${preview.data.role}`)} · {t('sharing.expires', { date: formatDate(preview.data.expiresAt, currentLocale()) })}</p>
              </div>
              <div className="flex w-full gap-2">
                <Button variant="outline" size="lg" className="h-11 flex-1" disabled={busy} onClick={() => respond(false)}>{t('invitations.reject')}</Button>
                <Button size="lg" className="h-11 flex-1" disabled={busy} onClick={() => respond(true)}>{t('invitations.accept')}</Button>
              </div>
            </div>
          )
        )}
      </div>
    </>
  )
}
