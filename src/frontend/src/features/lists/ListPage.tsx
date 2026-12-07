import { useEffect, useMemo, useState } from 'react'
import { useNavigate, useParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import { CheckCheck, ChevronDown, MoreVertical, Pencil, ShoppingCart, Trash2, UserPlus, Users } from 'lucide-react'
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
import { AppIcon } from '@/components/common/AppIcon'
import { categoryName } from '@/features/settings/categoryName'
import { CompleteTripDialog } from '@/features/shopping/CompleteTripDialog'
import { ShareSheet } from '@/features/sharing/ShareSheet'
import { AddItemBar } from './AddItemBar'
import { ItemEditSheet } from './ItemEditSheet'
import { ItemRow } from './ItemRow'
import { ListFormDialog } from './ListFormDialog'
import { categoryEmoji } from '@/data/categories'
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
        {[0, 1, 2, 3].map((i) => <Skeleton key={i} className="h-13 rounded-xl" />)}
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
        title={
          <span className="flex items-center gap-2">
            <span className="flex size-7 shrink-0 items-center justify-center rounded-lg text-white" style={{ background: list.colour }}><AppIcon name={list.icon} className="size-4" /></span>
            <span className="truncate">{list.name}</span>
          </span>
        }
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
                <Button variant="ghost" size="icon-lg" className="rounded-full" aria-label={t('common.more')}><MoreVertical className="size-5" /></Button>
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
      >
        <div className="mx-auto h-1 max-w-2xl bg-muted">
          <div className="h-full transition-[width] duration-500" style={{ width: `${total ? (done / total) * 100 : 0}%`, background: list.colour }} />
        </div>
      </PageHeader>

      <div className="mx-auto flex max-w-2xl flex-col gap-4 px-4 py-4">
        {!readOnly && <AddItemBar listId={list.id} items={items} />}
        {readOnly && <p className="rounded-xl bg-muted px-4 py-3 text-sm text-muted-foreground">{t('lists.viewerNotice')}</p>}

        <div className="flex items-center justify-between text-sm text-muted-foreground">
          <span>{t('lists.progress', { done, total })}</span>
          {estimate > 0 && <span>{t('lists.estimate', { amount: formatMoney(estimate, list.currency, locale) })}</span>}
        </div>

        {total === 0 ? (
          <EmptyState icon="🥕" title={t('items.emptyTitle')} description={t('items.emptyDescription')} />
        ) : (
          <div className="flex flex-col gap-5">
            {groups.open.map((g) => (
              <section key={g.category.id}>
                <h3 className="mb-1.5 flex items-center gap-2 px-1 text-xs font-semibold tracking-wide text-muted-foreground uppercase">
                  <span className="text-base leading-none" aria-hidden="true">{categoryEmoji(g.category.id)}</span>
                  {categoryName(g.category, t)}
                  <span className="font-normal">{g.items.length}</span>
                </h3>
                <div className="divide-y divide-border/60 overflow-hidden rounded-2xl border border-border/70 bg-card shadow-xs">
                  {g.items.map((i) => <ItemRow key={i.id} item={i} currency={list.currency} onToggle={() => toggle(i)} onOpen={() => setEditing(i)} readOnly={readOnly} />)}
                </div>
              </section>
            ))}
            {groups.purchased.length > 0 && (
              <section>
                <button className="mb-1.5 flex w-full items-center gap-1 px-1 text-xs font-semibold tracking-wide text-muted-foreground uppercase" onClick={() => setShowPurchased((v) => !v)}>
                  <ChevronDown className={`size-4 transition-transform ${showPurchased ? '' : '-rotate-90'}`} />
                  {t('items.purchasedSection', { count: groups.purchased.length })}
                </button>
                {showPurchased && (
                  <div className="divide-y divide-border/40 rounded-2xl border border-dashed border-border/70">
                    {groups.purchased.map((i) => <ItemRow key={i.id} item={i} currency={list.currency} onToggle={() => toggle(i)} onOpen={() => setEditing(i)} readOnly={readOnly} />)}
                  </div>
                )}
                {!readOnly && (
                  <Button variant="secondary" className="mt-3 h-11 w-full rounded-xl" onClick={() => setCompleting(true)}>
                    <CheckCheck /> {t('trip.complete')}
                  </Button>
                )}
              </section>
            )}
          </div>
        )}
      </div>

      {total > 0 && !readOnly && (
        <Button
          size="lg"
          onClick={() => navigate(`/lists/${list.id}/shop`)}
          className="fixed right-4 bottom-[calc(5.25rem+env(safe-area-inset-bottom))] z-20 h-14 rounded-2xl px-5 text-base shadow-lg shadow-primary/25"
          data-testid="start-shopping"
        >
          <ShoppingCart className="size-5" /> {t('shopping.start')}
        </Button>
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
