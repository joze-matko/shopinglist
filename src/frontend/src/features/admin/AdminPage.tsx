import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import type { TFunction } from 'i18next'
import { useInfiniteQuery, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Ban, CheckCircle2, Copy, KeyRound, Plus, Share2, ShieldAlert, Trash2 } from 'lucide-react'
import { toast } from 'sonner'
import { PageHeader } from '@/components/common/PageHeader'
import { EmptyState } from '@/components/common/EmptyState'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Badge } from '@/components/ui/badge'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { authStore } from '@/auth/session'
import { useStore } from '@/lib/store'
import { api, type AdminConfigDto, type AdminUserDto, type PasskeySetupLinkDto } from '@/sync/endpoints'
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { ApiError } from '@/sync/api'
import { formatDate } from '@/lib/format'
import { currentLocale } from '@/i18n'

export function AdminPage() {
  const { t } = useTranslation()
  const account = useStore(authStore).account
  if (!account?.isAdmin) return (<><PageHeader title={t('admin.title')} back="/settings" /><EmptyState icon={<ShieldAlert />} title={t('admin.forbidden')} /></>)
  return (
    <>
      <PageHeader title={t('admin.title')} back="/settings" />
      <div className="mx-auto max-w-3xl px-4 py-4">
        <Tabs defaultValue="users">
          <TabsList className="w-full">
            <TabsTrigger value="users">{t('admin.users')}</TabsTrigger>
            <TabsTrigger value="allowlist">{t('admin.allowlist')}</TabsTrigger>
            <TabsTrigger value="config">{t('admin.configuration')}</TabsTrigger>
          </TabsList>
          <TabsContent value="users" className="mt-4"><UsersTab /></TabsContent>
          <TabsContent value="allowlist" className="mt-4"><AllowlistTab /></TabsContent>
          <TabsContent value="config" className="mt-4"><ConfigTab /></TabsContent>
        </Tabs>
      </div>
    </>
  )
}

const onError = (t: TFunction) => (e: unknown) => toast.error(t(`errors.${e instanceof ApiError ? e.code : 'generic'}`, t('errors.generic')))

function UsersTab() {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const me = useStore(authStore).account
  const locale = currentLocale()
  const stats = useQuery({ queryKey: ['admin', 'stats'], queryFn: api.admin.stats })
  const users = useInfiniteQuery({
    queryKey: ['admin', 'users'],
    queryFn: ({ pageParam }) => api.admin.users(pageParam ?? undefined),
    initialPageParam: null as string | null,
    getNextPageParam: (p) => p.continuation,
  })
  const update = useMutation({
    mutationFn: ({ id, patch }: { id: string; patch: Partial<Pick<AdminUserDto, 'status' | 'role'>> }) => api.admin.updateUser(id, patch),
    onSuccess: () => void qc.invalidateQueries({ queryKey: ['admin'] }),
    onError: onError(t),
  })
  const all = users.data?.pages.flatMap((p) => p.items) ?? []
  return (
    <div className="grid gap-4">
      {stats.data && (
        <div className="grid grid-cols-2 gap-2 sm:grid-cols-4">
          {(['registeredUsers', 'activeUsers', 'pendingUsers', 'disabledUsers'] as const).map((k) => (
            <div key={k} className="rounded-[20px] bg-card shadow-card p-3">
              <div className="text-2xl font-bold tabular-nums">{stats.data[k]}</div>
              <div className="text-xs text-muted-foreground">{t(`admin.stats.${k}`)}</div>
            </div>
          ))}
        </div>
      )}
      <div className="ios-group">
        {all.map((u) => (
          <div key={u.userId} className="flex flex-wrap items-center gap-2 p-3">
            <div className="min-w-0 flex-1">
              <div className="flex items-center gap-2 truncate font-medium">
                {u.displayName}
                {u.role === 'SystemAdmin' && <Badge variant="secondary">{t('admin.admin')}</Badge>}
                <Badge variant={u.status === 'Active' ? 'outline' : u.status === 'Disabled' ? 'destructive' : 'default'}>{t(`admin.status.${u.status}`)}</Badge>
              </div>
              <div className="truncate text-xs text-muted-foreground">{u.email} · {formatDate(u.registrationDate, locale)}{u.lastLoginDate && ` · ${t('admin.lastLogin', { date: formatDate(u.lastLoginDate, locale) })}`}</div>
            </div>
            {u.userId !== me?.userId && (
              u.status === 'Active' ? (
                <Button variant="outline" size="sm" onClick={() => update.mutate({ id: u.userId, patch: { status: 'Disabled' } })}><Ban /> {t('admin.disable')}</Button>
              ) : (
                <Button size="sm" onClick={() => update.mutate({ id: u.userId, patch: { status: 'Active' } })}><CheckCircle2 /> {u.status === 'PendingApproval' ? t('admin.approve') : t('admin.enable')}</Button>
              )
            )}
          </div>
        ))}
      </div>
      {users.hasNextPage && <Button variant="outline" onClick={() => users.fetchNextPage()}>{t('common.loadMore')}</Button>}
    </div>
  )
}

function AllowlistTab() {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const [email, setEmail] = useState('')
  const locale = currentLocale()
  const list = useQuery({ queryKey: ['admin', 'allowlist'], queryFn: api.admin.allowlist })
  const add = useMutation({ mutationFn: () => api.admin.addAllowlist(email.trim()), onSuccess: () => { setEmail(''); void qc.invalidateQueries({ queryKey: ['admin', 'allowlist'] }) }, onError: onError(t) })
  const remove = useMutation({ mutationFn: (id: string) => api.admin.removeAllowlist(id), onSuccess: () => void qc.invalidateQueries({ queryKey: ['admin', 'allowlist'] }), onError: onError(t) })
  const [link, setLink] = useState<PasskeySetupLinkDto | null>(null)
  const createLink = useMutation({ mutationFn: (id: string) => api.admin.passkeyLink(id), onSuccess: setLink, onError: onError(t) })
  return (
    <div className="grid gap-4">
      <p className="text-sm text-muted-foreground">{t('admin.allowlistDescription')}</p>
      <form className="flex gap-2" onSubmit={(e) => { e.preventDefault(); if (email.includes('@')) add.mutate() }}>
        <Input type="email" value={email} onChange={(e) => setEmail(e.target.value)} placeholder="name@example.com" className="h-11" />
        <Button type="submit" size="lg" className="h-11" disabled={!email.includes('@') || add.isPending}><Plus /> {t('common.add')}</Button>
      </form>
      <div className="ios-group">
        {list.data?.map((a) => (
          <div key={a.id} className="flex items-center gap-2 p-3">
            <div className="min-w-0 flex-1"><div className="truncate text-sm font-medium">{a.email}</div><div className="text-xs text-muted-foreground">{formatDate(a.addedAt, locale)}</div></div>
            <Button variant="ghost" size="sm" className="rounded-full text-primary" disabled={createLink.isPending} onClick={() => createLink.mutate(a.id)} data-testid="passkey-link">
              <KeyRound /> {t('passkeys.adminLink')}
            </Button>
            <Button variant="ghost" size="icon" aria-label={t('common.delete')} onClick={() => remove.mutate(a.id)}><Trash2 /></Button>
          </div>
        ))}
        {list.data?.length === 0 && <p className="p-4 text-sm text-muted-foreground">{t('admin.allowlistEmpty')}</p>}
      </div>
      <PasskeyLinkDialog link={link} onClose={() => setLink(null)} />
    </div>
  )
}

/** Shows an administrator's one-time passkey setup link, to copy or share with the person. */
function PasskeyLinkDialog({ link, onClose }: { link: PasskeySetupLinkDto | null; onClose: () => void }) {
  const { t } = useTranslation()
  const locale = currentLocale()
  // Fragment, not query: the token never reaches server or proxy logs.
  const url = link ? `${window.location.origin}/passkey-setup#${encodeURIComponent(link.token)}` : ''
  const copy = async () => {
    try {
      await navigator.clipboard.writeText(url)
      toast.success(t('passkeys.copied'))
    } catch {
      toast.error(t('errors.generic'))
    }
  }
  const share = () => void navigator.share({ title: t('passkeys.adminLinkTitle'), text: t('passkeys.adminLinkShareText'), url }).catch(() => undefined)
  return (
    <Dialog open={link !== null} onOpenChange={(open) => !open && onClose()}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>{t('passkeys.adminLinkTitle')}</DialogTitle>
          {link && <DialogDescription>{t('passkeys.adminLinkDescription', { email: link.email, date: formatDate(link.expiresAt, locale) })}</DialogDescription>}
        </DialogHeader>
        <Input readOnly value={url} onFocus={(e) => e.currentTarget.select()} className="h-11 font-mono text-xs" data-testid="passkey-link-url" />
        <div className="flex gap-2">
          <Button variant="secondary" size="lg" className="h-11 flex-1 rounded-full" onClick={() => void copy()}><Copy /> {t('passkeys.copy')}</Button>
          {'share' in navigator && <Button size="lg" className="h-11 flex-1 rounded-full" onClick={share}><Share2 /> {t('passkeys.share')}</Button>}
        </div>
      </DialogContent>
    </Dialog>
  )
}

function ConfigTab() {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const cfg = useQuery({ queryKey: ['admin', 'config'], queryFn: api.admin.configuration })
  const [draft, setDraft] = useState<AdminConfigDto | null>(null)
  useEffect(() => {
    if (cfg.data) setDraft(cfg.data)
  }, [cfg.data])
  const save = useMutation({ mutationFn: (c: AdminConfigDto) => api.admin.updateConfiguration(c), onSuccess: (c) => { qc.setQueryData(['admin', 'config'], c); toast.success(t('common.saved')) }, onError: onError(t) })
  if (!draft) return null
  return (
    <div className="grid gap-4">
      <div className="grid gap-2 rounded-[20px] bg-card shadow-card p-4">
        <label className="text-sm font-medium">{t('admin.registrationMode')}</label>
        <Select value={draft.registrationMode} onValueChange={(v) => setDraft({ ...draft, registrationMode: v as AdminConfigDto['registrationMode'] })}>
          <SelectTrigger className="w-full"><SelectValue /></SelectTrigger>
          <SelectContent>
            {(['Disabled', 'Allowlist', 'InvitationOnly', 'Public'] as const).map((m) => <SelectItem key={m} value={m}>{t(`admin.modes.${m}`)}</SelectItem>)}
          </SelectContent>
        </Select>
        <p className="text-xs text-muted-foreground">{t(`admin.modesHelp.${draft.registrationMode}`)}</p>
      </div>
      <div className="grid gap-2 rounded-[20px] bg-card shadow-card p-4">
        <h3 className="text-sm font-medium">{t('admin.limits')}</h3>
        {Object.entries(draft.limits).map(([k, v]) => (
          <label key={k} className="flex items-center gap-3 text-sm">
            <span className="flex-1">{t(`admin.limit.${k}`, k)}</span>
            <Input type="number" min={0} className="h-9 w-28 text-right" value={v} onChange={(e) => setDraft({ ...draft, limits: { ...draft.limits, [k]: Number(e.target.value) } })} />
          </label>
        ))}
      </div>
      <Button size="lg" className="h-11" onClick={() => save.mutate(draft)} disabled={save.isPending}>{t('common.save')}</Button>
    </div>
  )
}
