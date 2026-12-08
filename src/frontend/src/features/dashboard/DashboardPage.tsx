import { useMemo, useState } from 'react'
import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useLiveQuery } from 'dexie-react-hooks'
import { ChevronDown, Home, Plus, UserRound } from 'lucide-react'
import { PageHeader } from '@/components/common/PageHeader'
import { SyncIndicator } from '@/components/common/SyncIndicator'
import { EmptyState } from '@/components/common/EmptyState'
import { BottomToolbar, ToolbarButton } from '@/components/common/BottomToolbar'
import { AppIcon } from '@/components/common/AppIcon'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { getDb } from '@/data/db'
import type { ShoppingList } from '@/data/types'
import { useAccountKey, useLists } from '@/hooks/useData'
import { authStore } from '@/auth/session'
import { useStore } from '@/lib/store'
import { ListCard } from '@/features/lists/ListCard'
import { ListFormDialog } from '@/features/lists/ListFormDialog'
import { PendingInvitations } from '@/features/invitations/PendingInvitations'
import { InstallBanner } from '@/features/pwa/InstallBanner'
import { ThemeToggle } from '@/app/ThemeToggle'
import { listGradient } from '@/data/categories'
import { currentLocale } from '@/i18n'

export function DashboardPage() {
  const { t } = useTranslation()
  const lists = useLists()
  const key = useAccountKey()
  const auth = useStore(authStore)
  const members = useLiveQuery(() => getDb().members.toArray(), [key]) ?? []
  const households = useLiveQuery(() => getDb().households.toArray(), [key]) ?? []
  const [creating, setCreating] = useState(false)
  const [showArchived, setShowArchived] = useState(false)

  const memberCounts = useMemo(() => {
    const m = new Map<string, number>()
    members.forEach((x) => m.set(x.listId, (m.get(x.listId) ?? 0) + 1))
    return m
  }, [members])

  const groups = useMemo(() => {
    const active = (lists ?? []).filter((l) => !l.isArchived)
    const sortFn = (a: ShoppingList, b: ShoppingList) => Number(b.isFavourite) - Number(a.isFavourite) || (b.lastOpenedAt ?? b.updatedAt).localeCompare(a.lastOpenedAt ?? a.updatedAt)
    const personal = active.filter((l) => !l.householdId).sort(sortFn)
    const byHousehold = new Map<string, ShoppingList[]>()
    active.filter((l) => l.householdId).forEach((l) => byHousehold.set(l.householdId!, [...(byHousehold.get(l.householdId!) ?? []), l]))
    const recent = [...active].filter((l) => l.lastOpenedAt).sort((a, b) => b.lastOpenedAt!.localeCompare(a.lastOpenedAt!)).slice(0, 3)
    const archived = (lists ?? []).filter((l) => l.isArchived)
    return { personal, byHousehold: [...byHousehold.entries()].map(([id, ls]) => ({ id, name: households.find((h) => h.id === id)?.name ?? t('households.household'), lists: ls.sort(sortFn) })), recent, archived }
  }, [lists, households, t])

  return (
    <>
      <PageHeader
        title={t('app.name')}
        eyebrow={new Date().toLocaleDateString(currentLocale(), { weekday: 'long', day: 'numeric', month: 'long' })}
        actions={
          <>
            <SyncIndicator />
            <ThemeToggle />
            <Button variant="ghost" size="icon-lg" className="rounded-full" asChild aria-label={auth.account ? t('settings.account') : t('auth.signIn')}>
              <Link to={auth.account ? '/settings' : '/signin'}>
                {auth.account ? (
                  <span className="bg-brand flex size-[32px] items-center justify-center rounded-full text-[14px] font-bold text-white shadow-glow">{auth.account.displayName.slice(0, 1).toUpperCase()}</span>
                ) : (
                  <UserRound className="size-6" />
                )}
              </Link>
            </Button>
          </>
        }
      />
      <div className="mx-auto flex max-w-2xl flex-col gap-7 px-4 pt-2 pb-4">
        <InstallBanner />
        {auth.status === 'signed-in' && <PendingInvitations />}

        {lists === undefined ? (
          <div className="ios-group [--ios-inset:72px]">
            {[0, 1, 2].map((i) => <div key={i} className="flex h-[72px] items-center gap-3.5 px-3.5"><Skeleton className="size-11 rounded-[14px]" /><Skeleton className="h-4 flex-1" /></div>)}
          </div>
        ) : lists.length === 0 ? (
          <EmptyState
            icon="🧺"
            title={t('dashboard.emptyTitle')}
            description={t('dashboard.emptyDescription')}
            action={<Button size="lg" className="h-12 rounded-full px-7 text-[17px] font-semibold" onClick={() => setCreating(true)}><Plus className="size-5" /> {t('lists.new')}</Button>}
          />
        ) : (
          <>
            {groups.recent.length > 1 && (
              <section>
                <h2 className="ios-section-header">{t('dashboard.recent')}</h2>
                <div className="-mx-4 flex snap-x gap-3 overflow-x-auto px-4 pt-0.5 pb-3 [scrollbar-width:none]">
                  {groups.recent.map((l) => (
                    <Link
                      key={l.id}
                      to={`/lists/${l.id}`}
                      className="relative flex h-[108px] w-[150px] shrink-0 snap-start flex-col justify-between overflow-hidden rounded-[22px] p-3.5 text-white shadow-card transition-transform active:scale-[0.97]"
                      style={{ background: listGradient(l.colour) }}
                    >
                      <span className="absolute -top-6 -right-6 size-20 rounded-full bg-white/20" aria-hidden="true" />
                      <span className="relative flex size-9 items-center justify-center rounded-xl bg-white/25 backdrop-blur-sm"><AppIcon name={l.icon} className="size-5" /></span>
                      <span className="relative min-w-0">
                        <span className="block truncate text-[16px] leading-5 font-bold">{l.name}</span>
                        <span className="block text-[12px] font-medium tabular-nums opacity-85">{l.itemCount === 0 ? t('lists.empty') : t('lists.progress', { done: l.purchasedCount, total: l.itemCount })}</span>
                      </span>
                    </Link>
                  ))}
                </div>
              </section>
            )}
            <section>
              <h2 className="ios-section-header">{t('dashboard.myLists')}</h2>
              {groups.personal.length === 0 ? (
                <p className="px-4 text-[15px] text-muted-foreground">{t('dashboard.noPersonal')}</p>
              ) : (
                <div className="ios-group [--ios-inset:72px]">{groups.personal.map((l) => <ListCard key={l.id} list={l} memberCount={memberCounts.get(l.id) ?? 1} />)}</div>
              )}
            </section>
            {groups.byHousehold.map((g) => (
              <section key={g.id}>
                <h2 className="ios-section-header flex items-center gap-1.5"><Home className="size-3.5" /> {g.name}</h2>
                <div className="ios-group [--ios-inset:72px]">{g.lists.map((l) => <ListCard key={l.id} list={l} memberCount={memberCounts.get(l.id) ?? 1} />)}</div>
              </section>
            ))}
            {groups.archived.length > 0 && (
              <section>
                <button className="ios-section-header flex items-center gap-1" onClick={() => setShowArchived((v) => !v)}>
                  <ChevronDown className={`size-3.5 transition-transform ${showArchived ? '' : '-rotate-90'}`} /> {t('dashboard.archived', { count: groups.archived.length })}
                </button>
                {showArchived && <div className="ios-group [--ios-inset:72px]">{groups.archived.map((l) => <ListCard key={l.id} list={l} memberCount={memberCounts.get(l.id) ?? 1} />)}</div>}
              </section>
            )}
          </>
        )}
      </div>
      {lists && lists.length > 0 && (
        <BottomToolbar>
          <ToolbarButton prominent onClick={() => setCreating(true)} data-testid="create-list" icon={<Plus strokeWidth={2.6} />}>
            {t('lists.new')}
          </ToolbarButton>
        </BottomToolbar>
      )}
      <ListFormDialog open={creating} onOpenChange={setCreating} />
    </>
  )
}
