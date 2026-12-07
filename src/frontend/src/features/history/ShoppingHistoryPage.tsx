import { useMemo, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useInfiniteQuery } from '@tanstack/react-query'
import { ChevronDown, History } from 'lucide-react'
import { PageHeader } from '@/components/common/PageHeader'
import { EmptyState } from '@/components/common/EmptyState'
import { Button } from '@/components/ui/button'
import { useLists, useTrips } from '@/hooks/useData'
import { api, type TripDto } from '@/sync/endpoints'
import { authStore } from '@/auth/session'
import { useStore } from '@/lib/store'
import { formatDateTime } from '@/lib/format'
import { formatMoney } from '@/lib/money'
import { formatQuantity } from '@/lib/quantity'
import { currentLocale } from '@/i18n'
import { cn } from '@/lib/utils'

/**
 * Shopping history. Trips completed on this device are always available offline; when signed in,
 * selecting a list loads that list's server history (including trips by other members), paginated.
 */
export function ShoppingHistoryPage() {
  const { t } = useTranslation()
  const localTrips = useTrips() ?? []
  const lists = useLists() ?? []
  const auth = useStore(authStore)
  const [listId, setListId] = useState<string | null>(null)
  const serverEnabled = auth.status === 'signed-in' && listId !== null && (lists.find((l) => l.id === listId)?.serverVersion ?? 0) > 0

  const server = useInfiniteQuery({
    queryKey: ['trips', listId],
    queryFn: ({ pageParam }) => api.trips(listId!, pageParam ?? undefined),
    initialPageParam: null as string | null,
    getNextPageParam: (last) => last.continuation,
    enabled: serverEnabled,
  })

  const trips: TripDto[] = useMemo(() => {
    const local = localTrips.filter((tr) => !listId || tr.listId === listId).map((tr) => ({ ...tr, completedByName: null }))
    if (!serverEnabled) return local
    const remote = server.data?.pages.flatMap((p) => p.items) ?? []
    const ids = new Set(remote.map((r) => r.id))
    return [...remote, ...local.filter((l) => !ids.has(l.id))].sort((a, b) => b.completedAt.localeCompare(a.completedAt))
  }, [localTrips, listId, serverEnabled, server.data])

  return (
    <>
      <PageHeader title={t('history.title')} />
      <div className="mx-auto grid max-w-2xl gap-3 px-4 py-4">
        <div className="-mx-4 flex gap-2 overflow-x-auto px-4 pb-1">
          <Chip active={listId === null} onClick={() => setListId(null)}>{t('history.allOnDevice')}</Chip>
          {lists.map((l) => <Chip key={l.id} active={listId === l.id} onClick={() => setListId(l.id)}>{l.name}</Chip>)}
        </div>
        {trips.length === 0 && !server.isLoading && <EmptyState icon={<History />} title={t('history.emptyTitle')} description={t('history.emptyDescription')} />}
        {trips.map((trip) => <TripCard key={trip.id} trip={trip} />)}
        {server.hasNextPage && <Button variant="outline" onClick={() => server.fetchNextPage()} disabled={server.isFetchingNextPage}>{t('common.loadMore')}</Button>}
      </div>
    </>
  )
}

function Chip({ active, onClick, children }: { active: boolean; onClick: () => void; children: React.ReactNode }) {
  return (
    <button onClick={onClick} className={cn('shrink-0 rounded-full border px-3.5 py-1.5 text-sm font-medium transition-colors', active ? 'border-primary bg-primary text-primary-foreground' : 'bg-card')}>
      {children}
    </button>
  )
}

function TripCard({ trip }: { trip: TripDto }) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  const locale = currentLocale()
  return (
    <div className="rounded-2xl border bg-card shadow-xs">
      <button className="flex w-full items-center gap-3 p-4 text-left" onClick={() => setOpen((o) => !o)}>
        <div className="min-w-0 flex-1">
          <div className="truncate font-semibold">{trip.listName}</div>
          <div className="text-xs text-muted-foreground">
            {formatDateTime(trip.completedAt, locale)} · {t('history.items', { count: trip.itemCount })}
            {trip.completedByName && ` · ${trip.completedByName}`}
          </div>
        </div>
        {trip.totalMinor !== null && <span className="font-semibold tabular-nums">{formatMoney(trip.totalMinor, trip.currency, locale)}</span>}
        <ChevronDown className={cn('size-4 text-muted-foreground transition-transform', open && 'rotate-180')} />
      </button>
      {open && (
        <ul className="divide-y border-t px-4 text-sm">
          {trip.items.map((i, idx) => (
            <li key={idx} className="flex justify-between gap-2 py-2">
              <span className="truncate">{i.name}</span>
              <span className="shrink-0 text-muted-foreground tabular-nums">
                {formatQuantity(i.quantityMilli, locale)} {t(`units.${i.unit}`, i.unit)}
                {i.priceMinor !== null && ` · ${formatMoney(i.priceMinor, trip.currency, locale)}`}
              </span>
            </li>
          ))}
        </ul>
      )}
    </div>
  )
}
