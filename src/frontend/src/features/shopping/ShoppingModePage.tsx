import { useEffect, useMemo, useRef, useState } from 'react'
import { useNavigate, useParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import { CheckCheck, Eye, EyeOff, PartyPopper, Undo2, X } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { SyncIndicator } from '@/components/common/SyncIndicator'
import { useCategories, useItems, useList } from '@/hooks/useData'
import { togglePurchased } from '@/data/repository'
import type { ShoppingItem } from '@/data/types'
import { syncEngine } from '@/sync/engine'
import { categoryName } from '@/features/settings/categoryName'
import { ItemRow } from '@/features/lists/ItemRow'
import { groupItems } from '@/features/lists/grouping'
import { CompleteTripDialog } from './CompleteTripDialog'

/**
 * Focused one-handed shopping view: large targets, grouped by category, purchased items sink to the
 * bottom, undo for accidental taps, no navigation chrome and never any advertising.
 */
export function ShoppingModePage() {
  const { listId } = useParams()
  const navigate = useNavigate()
  const { t } = useTranslation()
  const list = useList(listId)
  const items = useItems(listId)
  const categories = useCategories()
  const [hidePurchased, setHidePurchased] = useState(false)
  const [completing, setCompleting] = useState(false)
  const [undoStack, setUndoStack] = useState<ShoppingItem[]>([])
  const wakeLock = useRef<WakeLockSentinel | null>(null)

  useEffect(() => {
    if (!listId) return
    syncEngine.setActiveList(listId)
    // Keep the screen on while shopping, where supported.
    navigator.wakeLock?.request('screen').then((w) => (wakeLock.current = w)).catch(() => undefined)
    return () => {
      syncEngine.setActiveList(null)
      void wakeLock.current?.release()
    }
  }, [listId])

  const groups = useMemo(() => groupItems(items ?? [], categories), [items, categories])
  if (!list || !items) return null
  const total = items.length
  const done = groups.purchased.length
  const pct = total ? Math.round((done / total) * 100) : 0

  const toggle = (item: ShoppingItem) => {
    void togglePurchased(item)
    if (!item.isPurchased) setUndoStack((s) => [...s.slice(-9), item])
    navigator.vibrate?.(10)
  }
  const undo = () => {
    const last = undoStack.at(-1)
    if (!last) return
    setUndoStack((s) => s.slice(0, -1))
    void togglePurchased({ ...last, isPurchased: true })
  }

  return (
    <div className="flex min-h-dvh flex-col">
      <header className="sticky top-0 z-20 bg-background/90 pt-[env(safe-area-inset-top)] backdrop-blur-xl">
        <div className="mx-auto flex h-14 max-w-2xl items-center gap-2 px-2">
          <Button variant="ghost" size="icon-lg" className="rounded-full" aria-label={t('shopping.exit')} onClick={() => navigate(`/lists/${list.id}`)}>
            <X className="size-6" />
          </Button>
          <div className="min-w-0 flex-1">
            <div className="truncate font-semibold">{list.name}</div>
            <div className="text-xs text-muted-foreground tabular-nums">{t('lists.progress', { done, total })}</div>
          </div>
          <SyncIndicator />
          <Button variant="ghost" size="icon-lg" className="rounded-full" aria-label={hidePurchased ? t('shopping.showPurchased') : t('shopping.hidePurchased')} onClick={() => setHidePurchased((v) => !v)}>
            {hidePurchased ? <EyeOff className="size-5" /> : <Eye className="size-5" />}
          </Button>
        </div>
        <div className="h-1.5 bg-muted">
          <div className="h-full bg-primary transition-[width] duration-500" style={{ width: `${pct}%` }} />
        </div>
      </header>

      <main className="mx-auto w-full max-w-2xl flex-1 px-3 pt-3 pb-36">
        {groups.open.length === 0 && (
          <div className="flex flex-col items-center gap-3 py-16 text-center">
            <PartyPopper className="size-14 text-primary" />
            <p className="text-xl font-semibold">{t('shopping.allDone')}</p>
            {done > 0 && <Button size="lg" className="h-12 rounded-full px-6 text-base" onClick={() => setCompleting(true)}><CheckCheck /> {t('trip.complete')}</Button>}
          </div>
        )}
        <div className="flex flex-col gap-4">
          {groups.open.map((g) => (
            <section key={g.category.id}>
              <h3 className="mb-1 px-2 text-sm font-semibold text-muted-foreground">{categoryName(g.category, t)}</h3>
              <div className="divide-y divide-border/60 overflow-hidden rounded-2xl border bg-card">
                {g.items.map((i) => <ItemRow key={i.id} item={i} currency={list.currency} onToggle={() => toggle(i)} large />)}
              </div>
            </section>
          ))}
          {!hidePurchased && groups.purchased.length > 0 && (
            <section>
              <h3 className="mb-1 px-2 text-sm font-semibold text-muted-foreground">{t('items.purchasedSection', { count: done })}</h3>
              <div className="divide-y divide-border/40 rounded-2xl border border-dashed">
                {groups.purchased.map((i) => <ItemRow key={i.id} item={i} currency={list.currency} onToggle={() => toggle(i)} large />)}
              </div>
            </section>
          )}
        </div>
      </main>

      <div className="fixed inset-x-0 bottom-0 z-20 border-t bg-background/95 pb-[env(safe-area-inset-bottom)] backdrop-blur-xl">
        <div className="mx-auto flex max-w-2xl gap-2 p-3">
          <Button variant="secondary" size="lg" className="h-14 flex-1 rounded-2xl text-base" disabled={undoStack.length === 0} onClick={undo}>
            <Undo2 className="size-5" /> {t('common.undo')}
          </Button>
          <Button size="lg" className="h-14 flex-[2] rounded-2xl text-base" disabled={done === 0} onClick={() => setCompleting(true)}>
            <CheckCheck className="size-5" /> {t('trip.complete')}
          </Button>
        </div>
      </div>
      <CompleteTripDialog open={completing} onOpenChange={setCompleting} list={list} items={groups.purchased} onCompleted={() => navigate(`/lists/${list.id}`)} />
    </div>
  )
}
