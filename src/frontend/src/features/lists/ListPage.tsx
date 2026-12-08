import { useEffect, useMemo, useState } from 'react'
import { useNavigate, useParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import { CheckCheck, ChevronDown, Ellipsis, Pencil, ShoppingCart, Trash2, UserPlus, Users } from 'lucide-react'
import { toast } from 'sonner'
import { PageHeader } from '@/components/common/PageHeader'
import { SyncIndicator } from '@/components/common/SyncIndicator'
import { EmptyState } from '@/components/common/EmptyState'
import { ConfirmDialog } from '@/components/common/ConfirmDialog'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuSeparator, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { useCategories, useItems, useList, useMembers } from '@/hooks/useData'
import { deleteList, markListOpened, togglePurchased } from '@/data/repository'
import type { ShoppingItem } from '@/data/types'
import { syncEngine } from '@/sync/engine'
import { authStore } from '@/auth/session'
import { useStore } from '@/lib/store'
import { formatMoney } from '@/lib/money'
import { currentLocale } from '@/i18n'
import { categoryName } from '@/features/settings/categoryName'
import { CompleteTripDialog } from '@/features/shopping/CompleteTripDialog'
import { ShareSheet } from '@/features/sharing/ShareSheet'
import { AddItemBar } from './AddItemBar'
import { ItemEditSheet } from './ItemEditSheet'
import { ItemRow } from './ItemRow'
import { ListFormDialog } from './ListFormDialog'
import { categoryEmoji, listColour, listGradient } from '@/data/categories'
import { BottomToolbar, ToolbarButton } from '@/components/common/BottomToolbar'
import { groupItems } from './grouping'

export function ListPage() {
  const { listId } = useParams()
  const navigate = useNavigate()
  const { t } = useTranslation()
  const list = useList(listId)
  const items = useItems(listId)
  const members = useMembers(listId) ?? []
  const categories = useCategories()
  const auth = useStore(authStore)
  const [editing, setEditing] = useState<ShoppingItem | null>(null)
  const [showPurchased, setShowPurchased] = useState(true)
  const [completing, setCompleting] = useState(false)
  const [sharing, setSharing] = useState(false)
  const [editList, setEditList] = useState(false)
  const [confirmDelete, setConfirmDelete] = useState(false)
  const locale = currentLocale()

  useEffect(() => {
    if (!listId) return
    void markListOpened(listId)
    syncEngine.setActiveList(listId)
    return () => syncEngine.setActiveList(null)
  }, [listId])

  const groups = useMemo(() => groupItems(items ?? [], categories), [items, categories])
  const total = items?.length ?? 0
  const done = groups.purchased.length
  const estimate = useMemo(() => (items ?? []).filter((i) => !i.isPurchased && i.estimatedPriceMinor !== null).reduce((s, i) => s + i.estimatedPriceMinor!, 0), [items])

  if (list === null) {
    return (
      <>
        <PageHeader title="" back="/" />
        <EmptyState icon="🍽️" title={t('lists.notFound')} description={t('lists.notFoundDescription')} action={<Button onClick={() => navigate('/')}>{t('common.backHome')}</Button>} />
      </>
    )
  }
  if (!list || !items) {
    return (
      <div className="mx-auto grid max-w-2xl gap-3 p-4 pt-20">
        {[0, 1, 2, 3].map((i) => <Skeleton key={i} className="h-13 rounded-[20px]" />)}
      </div>
    )
  }

  const readOnly = list.role === 'viewer'
  const toggle = (item: ShoppingItem) => {
    if (readOnly) return
    void togglePurchased(item)
    if (!item.isPurchased) toast(t('items.purchased', { name: item.name }), { duration: 2500, action: { label: t('common.undo'), onClick: () => void togglePurchased({ ...item, isPurchased: true }) } })
  }

  return (
    <>
      <PageHeader
        back="/"
        large
        title={<span style={{ color: listColour(list.colour) }}>{list.name}</span>}
        actions={
          <>
            <SyncIndicator />
            {auth.account && (
              <Button variant="ghost" size="icon-lg" className="rounded-full" aria-label={t('sharing.share')} onClick={() => setSharing(true)}>
                {members.length > 1 ? <span className="flex items-center gap-0.5 text-xs font-semibold"><Users className="size-4.5" />{members.length}</span> : <UserPlus className="size-5" />}
              </Button>
            )}
            <DropdownMenu>
              <DropdownMenuTrigger asChild>
                <Button variant="ghost" size="icon-lg" className="rounded-full" aria-label={t('common.more')}><Ellipsis className="size-6" /></Button>
              </DropdownMenuTrigger>
              <DropdownMenuContent align="end">
                {!readOnly && <DropdownMenuItem onClick={() => setEditList(true)}><Pencil /> {t('lists.edit')}</DropdownMenuItem>}
                {!readOnly && done > 0 && <DropdownMenuItem onClick={() => setCompleting(true)}><CheckCheck /> {t('trip.complete')}</DropdownMenuItem>}
                {list.role === 'owner' && (
                  <>
                    <DropdownMenuSeparator />
                    <DropdownMenuItem variant="destructive" onClick={() => setConfirmDelete(true)}><Trash2 /> {t('common.delete')}</DropdownMenuItem>
                  </>
                )}
              </DropdownMenuContent>
            </DropdownMenu>
          </>
        }
      />

      <div className="mx-auto flex max-w-2xl flex-col gap-4 px-4 pt-1 pb-4">
        {!readOnly && <AddItemBar listId={list.id} items={items} />}
        {readOnly && <p className="rounded-xl bg-muted px-4 py-3 text-sm text-muted-foreground">{t('lists.viewerNotice')}</p>}

        {total > 0 && (
          <div className="rounded-[20px] bg-card px-4 py-3.5 shadow-card">
            <div className="flex items-baseline justify-between gap-3">
              <span className="text-[15px] font-semibold tabular-nums">{t('lists.progress', { done, total })}</span>
              {estimate > 0 && <span className="text-[13px] text-muted-foreground tabular-nums">{t('lists.estimate', { amount: formatMoney(estimate, list.currency, locale) })}</span>}
            </div>
            <div className="mt-2.5 h-2 overflow-hidden rounded-full bg-muted">
              <div className="h-full rounded-full transition-[width] duration-500" style={{ width: `${(done / total) * 100}%`, background: listGradient(list.colour) }} />
            </div>
          </div>
        )}

        {total === 0 ? (
          <EmptyState icon="🥕" title={t('items.emptyTitle')} description={t('items.emptyDescription')} />
        ) : (
          <div className="flex flex-col gap-5">
            {groups.open.map((g) => (
              <section key={g.category.id}>
                <h3 className="flex items-center gap-2.5 px-1 pb-2 text-[16px] font-bold tracking-tight">
                  <span
                    className="flex size-8 items-center justify-center rounded-[10px] text-[17px] leading-none"
                    style={{ background: `color-mix(in oklch, ${g.category.colour} 20%, transparent)` }}
                    aria-hidden="true"
                  >
                    {categoryEmoji(g.category.id)}
                  </span>
                  {categoryName(g.category, t)}
                  <span className="ml-auto rounded-full bg-card px-2.5 py-0.5 text-[12px] font-semibold text-muted-foreground tabular-nums shadow-card">{g.items.length}</span>
                </h3>
                <div className="ios-group [--ios-inset:52px]">
                  {g.items.map((i) => <ItemRow key={i.id} item={i} currency={list.currency} onToggle={() => toggle(i)} onOpen={() => setEditing(i)} readOnly={readOnly} />)}
                </div>
              </section>
            ))}
            {groups.purchased.length > 0 && (
              <section>
                <button className="ios-section-header flex w-full items-center gap-1" onClick={() => setShowPurchased((v) => !v)}>
                  <ChevronDown className={`size-3.5 transition-transform ${showPurchased ? '' : '-rotate-90'}`} />
                  {t('items.purchasedSection', { count: groups.purchased.length })}
                </button>
                {showPurchased && (
                  <div className="ios-group [--ios-inset:52px]">
                    {groups.purchased.map((i) => <ItemRow key={i.id} item={i} currency={list.currency} onToggle={() => toggle(i)} onOpen={() => setEditing(i)} readOnly={readOnly} />)}
                  </div>
                )}
              </section>
            )}
          </div>
        )}
      </div>

      {total > 0 && !readOnly && (
        <BottomToolbar className="justify-between">
          <ToolbarButton onClick={() => setCompleting(true)} disabled={done === 0} icon={<CheckCheck />}>
            {t('trip.complete')}
          </ToolbarButton>
          <ToolbarButton prominent onClick={() => navigate(`/lists/${list.id}/shop`)} data-testid="start-shopping" icon={<ShoppingCart />}>
            {t('shopping.start')}
          </ToolbarButton>
        </BottomToolbar>
      )}

      <ItemEditSheet item={editing} currency={list.currency} onClose={() => setEditing(null)} readOnly={readOnly} />
      <CompleteTripDialog open={completing} onOpenChange={setCompleting} list={list} items={groups.purchased} />
      <ListFormDialog open={editList} onOpenChange={setEditList} list={list} />
      {auth.account && <ShareSheet open={sharing} onOpenChange={setSharing} list={list} members={members} />}
      <ConfirmDialog
        open={confirmDelete}
        onOpenChange={setConfirmDelete}
        title={t('lists.deleteTitle', { name: list.name })}
        description={members.length > 1 ? t('lists.deleteSharedWarning') : t('lists.deleteWarning')}
        confirmLabel={t('common.delete')}
        destructive
        onConfirm={async () => {
          await deleteList(list)
          navigate('/')
        }}
      />
    </>
  )
}
