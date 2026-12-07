import { useTranslation } from 'react-i18next'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Check, Mail, X } from 'lucide-react'
import { toast } from 'sonner'
import { Button } from '@/components/ui/button'
import { api } from '@/sync/endpoints'
import { syncEngine } from '@/sync/engine'
import { refreshHouseholds } from '@/features/households/householdSync'

/** Invitations addressed to the signed-in user's verified email address. */
export function PendingInvitations() {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['pending-invitations'], queryFn: api.pendingInvitations, staleTime: 120_000 })
  const respond = useMutation({
    mutationFn: async ({ key, accept }: { key: string; accept: boolean }) => (accept ? api.acceptInvitation({ key }) : api.rejectInvitation({ key })),
    onSuccess: (_r, v) => {
      void qc.invalidateQueries({ queryKey: ['pending-invitations'] })
      if (v.accept) {
        toast.success(t('invitations.accepted'))
        void refreshHouseholds()
        syncEngine.request({ discover: true, immediate: true })
      }
    },
    onError: () => toast.error(t('errors.generic')),
  })
  if (!q.data?.length) return null
  return (
    <section className="grid gap-2">
      <h2 className="flex items-center gap-1.5 text-sm font-medium text-muted-foreground"><Mail className="size-4" /> {t('invitations.pending')}</h2>
      {q.data.map((i) => (
        <div key={i.key} className="flex items-center gap-3 rounded-2xl border border-primary/30 bg-primary/5 p-3">
          <div className="min-w-0 flex-1 text-sm">
            <div className="font-medium">{i.targetName}</div>
            <div className="text-muted-foreground">{t(i.kind === 'list' ? 'invitations.fromList' : 'invitations.fromHousehold', { name: i.invitedByName })}</div>
          </div>
          <Button size="icon-lg" variant="outline" className="rounded-full" aria-label={t('invitations.reject')} onClick={() => respond.mutate({ key: i.key, accept: false })}><X /></Button>
          <Button size="icon-lg" className="rounded-full" aria-label={t('invitations.accept')} onClick={() => respond.mutate({ key: i.key, accept: true })}><Check /></Button>
        </div>
      ))}
    </section>
  )
}
