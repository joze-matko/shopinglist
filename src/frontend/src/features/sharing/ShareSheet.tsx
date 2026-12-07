import { useState } from 'react'
import { useNavigate } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Home, Link2, LogOut, Share2, Trash2, UserMinus, X } from 'lucide-react'
import { toast } from 'sonner'
import { Sheet, SheetContent, SheetDescription, SheetHeader, SheetTitle } from '@/components/ui/sheet'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { Separator } from '@/components/ui/separator'
import { ConfirmDialog } from '@/components/common/ConfirmDialog'
import { api } from '@/sync/endpoints'
import { ApiError } from '@/sync/api'
import { syncEngine } from '@/sync/engine'
import type { ListMember, ListRole, ShoppingList } from '@/data/types'
import { authStore } from '@/auth/session'
import { useStore } from '@/lib/store'
import { platform } from '@/platform'
import { formatDate } from '@/lib/format'
import { currentLocale } from '@/i18n'
import { getDb } from '@/data/db'

export function ShareSheet({ open, onOpenChange, list, members }: { open: boolean; onOpenChange: (o: boolean) => void; list: ShoppingList; members: ListMember[] }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const navigate = useNavigate()
  const me = useStore(authStore).account
  const [role, setRole] = useState<ListRole>('editor')
  const [email, setEmail] = useState('')
  const [confirmLeave, setConfirmLeave] = useState(false)
  const isOwner = list.role === 'owner'
  const synced = list.serverVersion > 0
  const locale = currentLocale()

  const invitations = useQuery({ queryKey: ['invitations', list.id], queryFn: () => api.listInvitations(list.id), enabled: open && isOwner && synced })

  const invite = useMutation({
    mutationFn: () => api.createListInvitation(list.id, role, email.trim() || null),
    onSuccess: async (inv) => {
      setEmail('')
      void qc.invalidateQueries({ queryKey: ['invitations', list.id] })
      const result = await platform.share.share({ title: t('sharing.inviteTitle', { name: list.name }), text: t('sharing.inviteText', { name: list.name }), url: platform.deepLinks.invitationUrl(inv.token) })
      if (result === 'copied') toast.success(t('sharing.linkCopied'))
      else if (result === 'failed') toast.message(t('sharing.copyManually'), { description: platform.deepLinks.invitationUrl(inv.token), duration: 20000 })
    },
    onError: (e) => toast.error(t(`errors.${e instanceof ApiError ? e.code : 'generic'}`, t('errors.generic'))),
  })

  const refreshMembers = () => syncEngine.request({ listIds: [list.id], immediate: true })

  const changeRole = async (m: ListMember, r: ListRole) => {
    try {
      await api.changeMemberRole(list.id, m.userId, r)
      refreshMembers()
    } catch (e) {
      toast.error(t(`errors.${e instanceof ApiError ? e.code : 'generic'}`, t('errors.generic')))
    }
  }

  const remove = async (m: ListMember) => {
    try {
      await api.removeMember(list.id, m.userId)
      if (m.userId === me?.userId) {
        await getDb().transaction('rw', [getDb().lists, getDb().items, getDb().members], async () => {
          await getDb().items.where('listId').equals(list.id).delete()
          await getDb().members.where('listId').equals(list.id).delete()
          await getDb().lists.delete(list.id)
        })
        navigate('/')
      } else refreshMembers()
    } catch (e) {
      toast.error(t(`errors.${e instanceof ApiError ? e.code : 'generic'}`, t('errors.generic')))
    }
  }

  return (
    <Sheet open={open} onOpenChange={onOpenChange}>
      <SheetContent side="bottom" className="max-h-[92dvh] overflow-y-auto rounded-t-3xl pb-[env(safe-area-inset-bottom)]">
        <div className="mx-auto grid w-full max-w-lg gap-5 px-4 pb-6">
          <SheetHeader className="px-0">
            <SheetTitle>{t('sharing.title')}</SheetTitle>
            <SheetDescription>{list.householdId ? t('sharing.householdNote') : t('sharing.description')}</SheetDescription>
          </SheetHeader>

          {!synced && <p className="rounded-xl bg-muted p-3 text-sm text-muted-foreground">{t('sharing.notSynced')}</p>}

          <section className="grid gap-2">
            <h3 className="text-sm font-semibold">{t('sharing.members', { count: members.length })}</h3>
            {members.map((m) => (
              <div key={m.userId} className="flex items-center gap-3 rounded-xl border p-2.5">
                <span className="flex size-9 shrink-0 items-center justify-center rounded-full bg-primary/15 font-semibold text-primary">{(m.displayName || '?').slice(0, 1).toUpperCase()}</span>
                <div className="min-w-0 flex-1">
                  <div className="truncate text-sm font-medium">{m.displayName || t('sharing.deletedUser')} {m.userId === me?.userId && <span className="text-muted-foreground">({t('sharing.you')})</span>}</div>
                  <div className="flex items-center gap-1 text-xs text-muted-foreground">
                    {m.source === 'household' && <Home className="size-3" />}
                    {t(`roles.${m.role}`)}
                  </div>
                </div>
                {isOwner && m.userId !== me?.userId && m.source === 'direct' && (
                  <>
                    <Select value={m.role} onValueChange={(r) => changeRole(m, r as ListRole)}>
                      <SelectTrigger size="sm" className="w-28"><SelectValue /></SelectTrigger>
                      <SelectContent>
                        <SelectItem value="editor">{t('roles.editor')}</SelectItem>
                        <SelectItem value="viewer">{t('roles.viewer')}</SelectItem>
                        <SelectItem value="owner">{t('roles.owner')}</SelectItem>
                      </SelectContent>
                    </Select>
                    <Button variant="ghost" size="icon" aria-label={t('sharing.remove')} onClick={() => remove(m)}><UserMinus /></Button>
                  </>
                )}
              </div>
            ))}
            {!isOwner && synced && (
              <Button variant="outline" className="mt-1" onClick={() => setConfirmLeave(true)}><LogOut /> {t('sharing.leave')}</Button>
            )}
          </section>

          {isOwner && synced && !list.householdId && (
            <>
              <Separator />
              <section className="grid gap-3">
                <h3 className="text-sm font-semibold">{t('sharing.invite')}</h3>
                <div className="grid grid-cols-[1fr_auto] gap-2">
                  <div className="grid gap-1.5">
                    <Label htmlFor="invite-email" className="text-xs text-muted-foreground">{t('sharing.emailOptional')}</Label>
                    <Input id="invite-email" type="email" inputMode="email" value={email} onChange={(e) => setEmail(e.target.value)} placeholder="ana@example.com" className="h-11" />
                  </div>
                  <div className="grid gap-1.5">
                    <Label className="text-xs text-muted-foreground">{t('sharing.role')}</Label>
                    <Select value={role} onValueChange={(r) => setRole(r as ListRole)}>
                      <SelectTrigger className="h-11! w-28"><SelectValue /></SelectTrigger>
                      <SelectContent>
                        <SelectItem value="editor">{t('roles.editor')}</SelectItem>
                        <SelectItem value="viewer">{t('roles.viewer')}</SelectItem>
                      </SelectContent>
                    </Select>
                  </div>
                </div>
                <Button size="lg" className="h-11" disabled={invite.isPending} onClick={() => invite.mutate()}>
                  <Share2 /> {t('sharing.createLink')}
                </Button>
                <p className="text-xs text-muted-foreground">{t('sharing.linkHint')}</p>
              </section>
              {(invitations.data?.length ?? 0) > 0 && (
                <section className="grid gap-2">
                  <h3 className="text-sm font-semibold">{t('sharing.activeLinks')}</h3>
                  {invitations.data!.map((i) => (
                    <div key={i.key} className="flex items-center gap-2 rounded-xl border p-2.5 text-sm">
                      <Link2 className="size-4 text-muted-foreground" />
                      <div className="min-w-0 flex-1">
                        <div className="truncate">{i.recipientEmail ?? t('sharing.anyone')} · {t(`roles.${i.role}`)}</div>
                        <div className="text-xs text-muted-foreground">{t('sharing.expires', { date: formatDate(i.expiresAt, locale) })}</div>
                      </div>
                      <Button variant="ghost" size="icon" aria-label={t('sharing.revoke')} onClick={async () => { await api.revokeInvitation(i.key); void qc.invalidateQueries({ queryKey: ['invitations', list.id] }) }}>
                        <Trash2 />
                      </Button>
                    </div>
                  ))}
                </section>
              )}
            </>
          )}
          <Button variant="ghost" onClick={() => onOpenChange(false)}><X /> {t('common.close')}</Button>
        </div>
      </SheetContent>
      <ConfirmDialog open={confirmLeave} onOpenChange={setConfirmLeave} title={t('sharing.leaveTitle', { name: list.name })} confirmLabel={t('sharing.leave')} destructive onConfirm={() => me && remove({ listId: list.id, userId: me.userId, displayName: me.displayName, role: list.role, source: 'direct' })} />
    </Sheet>
  )
}
