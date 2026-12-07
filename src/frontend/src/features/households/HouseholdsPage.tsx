import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Home, LogOut, Plus, Share2, UserMinus } from 'lucide-react'
import { toast } from 'sonner'
import { PageHeader } from '@/components/common/PageHeader'
import { EmptyState } from '@/components/common/EmptyState'
import { ConfirmDialog } from '@/components/common/ConfirmDialog'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Skeleton } from '@/components/ui/skeleton'
import { api, type HouseholdDto } from '@/sync/endpoints'
import { ApiError } from '@/sync/api'
import { authStore } from '@/auth/session'
import { useStore } from '@/lib/store'
import { platform } from '@/platform'
import { syncEngine } from '@/sync/engine'
import { refreshHouseholds } from './householdSync'

export function HouseholdsPage() {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const auth = useStore(authStore)
  const [name, setName] = useState('')
  const q = useQuery({
    queryKey: ['households'],
    queryFn: async () => {
      const h = await api.households()
      void refreshHouseholds()
      return h
    },
    enabled: auth.status === 'signed-in',
  })
  const create = useMutation({
    mutationFn: () => api.createHousehold(name.trim()),
    onSuccess: () => {
      setName('')
      void qc.invalidateQueries({ queryKey: ['households'] })
    },
    onError: (e) => toast.error(t(`errors.${e instanceof ApiError ? e.code : 'generic'}`, t('errors.generic'))),
  })

  if (auth.status !== 'signed-in') {
    return (
      <>
        <PageHeader title={t('households.title')} back="/settings" />
        <EmptyState icon={<Home />} title={t('households.signInRequired')} />
      </>
    )
  }

  return (
    <>
      <PageHeader title={t('households.title')} back="/settings" />
      <div className="mx-auto grid max-w-2xl gap-4 px-4 py-4">
        <p className="text-sm text-muted-foreground">{t('households.description')}</p>
        <form className="flex gap-2" onSubmit={(e) => { e.preventDefault(); if (name.trim()) create.mutate() }}>
          <Input value={name} maxLength={60} onChange={(e) => setName(e.target.value)} placeholder={t('households.namePlaceholder')} className="h-11" />
          <Button type="submit" size="lg" className="h-11" disabled={!name.trim() || create.isPending}><Plus /> {t('households.create')}</Button>
        </form>
        {q.isLoading && <Skeleton className="h-32 rounded-2xl" />}
        {q.data?.length === 0 && <EmptyState icon={<Home />} title={t('households.empty')} />}
        {q.data?.map((h) => <HouseholdCard key={h.id} household={h} onChanged={() => void qc.invalidateQueries({ queryKey: ['households'] })} />)}
      </div>
    </>
  )
}

function HouseholdCard({ household, onChanged }: { household: HouseholdDto; onChanged: () => void }) {
  const { t } = useTranslation()
  const me = useStore(authStore).account
  const [leaving, setLeaving] = useState(false)
  const isOwner = household.role === 'owner'

  const invite = async () => {
    try {
      const inv = await api.createHouseholdInvitation(household.id, null)
      const r = await platform.share.share({ title: t('households.inviteTitle', { name: household.name }), text: t('households.inviteText', { name: household.name }), url: platform.deepLinks.invitationUrl(inv.token) })
      if (r === 'copied') toast.success(t('sharing.linkCopied'))
      else if (r === 'failed') toast.message(t('sharing.copyManually'), { description: platform.deepLinks.invitationUrl(inv.token), duration: 20000 })
    } catch (e) {
      toast.error(t(`errors.${e instanceof ApiError ? e.code : 'generic'}`, t('errors.generic')))
    }
  }

  const removeMember = async (userId: string) => {
    try {
      await api.removeHouseholdMember(household.id, userId)
      onChanged()
      await refreshHouseholds()
      syncEngine.request({ discover: true, immediate: true })
    } catch (e) {
      toast.error(t(`errors.${e instanceof ApiError ? e.code : 'generic'}`, t('errors.generic')))
    }
  }

  return (
    <div className="grid gap-3 rounded-2xl border bg-card p-4 shadow-xs">
      <div className="flex items-center gap-3">
        <span className="flex size-10 items-center justify-center rounded-xl bg-primary/10 text-primary"><Home className="size-5" /></span>
        <div className="flex-1">
          <div className="font-semibold">{household.name}</div>
          <div className="text-xs text-muted-foreground">{t(`roles.household.${household.role}`)} · {t('households.memberCount', { count: household.members.length })}</div>
        </div>
        {isOwner && <Button variant="outline" onClick={invite}><Share2 /> {t('households.invite')}</Button>}
      </div>
      <div className="grid gap-1.5">
        {household.members.map((m) => (
          <div key={m.userId} className="flex items-center gap-2 text-sm">
            <span className="flex size-7 items-center justify-center rounded-full bg-muted text-xs font-semibold">{(m.displayName || '?').slice(0, 1).toUpperCase()}</span>
            <span className="flex-1">{m.displayName} {m.userId === me?.userId && <span className="text-muted-foreground">({t('sharing.you')})</span>}</span>
            <span className="text-xs text-muted-foreground">{t(`roles.household.${m.role}`)}</span>
            {isOwner && m.userId !== me?.userId && <Button variant="ghost" size="icon-sm" aria-label={t('sharing.remove')} onClick={() => removeMember(m.userId)}><UserMinus /></Button>}
          </div>
        ))}
      </div>
      {!isOwner && <Button variant="outline" onClick={() => setLeaving(true)}><LogOut /> {t('households.leave')}</Button>}
      <ConfirmDialog open={leaving} onOpenChange={setLeaving} title={t('households.leaveTitle', { name: household.name })} confirmLabel={t('households.leave')} destructive onConfirm={() => me && removeMember(me.userId)} />
    </div>
  )
}
