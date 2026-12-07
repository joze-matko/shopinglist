import { useMemo, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useLiveQuery } from 'dexie-react-hooks'
import { Plus, Search } from 'lucide-react'
import { toast } from 'sonner'
import { PageHeader } from '@/components/common/PageHeader'
import { EmptyState } from '@/components/common/EmptyState'
import { Input } from '@/components/ui/input'
import { Button } from '@/components/ui/button'
import { Tabs, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuLabel, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { useAccountKey, useCategories, useProducts } from '@/hooks/useData'
import { getDb } from '@/data/db'
import { addItem } from '@/data/repository'
import type { ProductHistoryEntry } from '@/data/types'
import { formatQuantity } from '@/lib/quantity'
import { formatMoney } from '@/lib/money'
import { formatRelative } from '@/lib/format'
import { currentLocale } from '@/i18n'
import { categoryName } from '@/features/settings/categoryName'
import { categoryEmoji } from '@/data/categories'
import { suggestProducts } from './suggestions'

export function ProductHistoryPage() {
  const { t } = useTranslation()
  const products = useProducts()
  const categories = useCategories()
  const key = useAccountKey()
  const lists = useLiveQuery(() => getDb().lists.filter((l) => !l.isArchived && l.role !== 'viewer').toArray(), [key]) ?? []
  const [query, setQuery] = useState('')
  const [tab, setTab] = useState<'recent' | 'frequent'>('recent')
  const locale = currentLocale()

  const shown = useMemo(() => {
    const all = products ?? []
    if (query.trim()) return suggestProducts(query, all, new Set(), 100)
    return tab === 'recent' ? all.slice(0, 100) : [...all].sort((a, b) => b.purchaseCount * 2 + b.addCount - (a.purchaseCount * 2 + a.addCount)).slice(0, 100)
  }, [products, query, tab])

  const reAdd = async (p: ProductHistoryEntry, listId: string) => {
    await addItem(listId, { name: p.name, quantityMilli: p.lastQuantityMilli, unit: p.lastUnit, categoryId: p.categoryId })
    toast.success(t('products.added', { name: p.name, list: lists.find((l) => l.id === listId)?.name ?? '' }))
  }

  return (
    <>
      <PageHeader title={t('products.title')} />
      <div className="mx-auto grid max-w-2xl gap-3 px-4 py-4">
        <div className="relative">
          <Search className="absolute top-1/2 left-3 size-4 -translate-y-1/2 text-muted-foreground" />
          <Input value={query} onChange={(e) => setQuery(e.target.value)} placeholder={t('products.search')} className="h-11 pl-9 text-base" />
        </div>
        {!query && (
          <Tabs value={tab} onValueChange={(v) => setTab(v as typeof tab)}>
            <TabsList className="w-full">
              <TabsTrigger value="recent">{t('products.recent')}</TabsTrigger>
              <TabsTrigger value="frequent">{t('products.frequent')}</TabsTrigger>
            </TabsList>
          </Tabs>
        )}
        {products?.length === 0 && <EmptyState icon="🍅" title={t('products.emptyTitle')} description={t('products.emptyDescription')} />}
        <div className="divide-y overflow-hidden rounded-2xl border bg-card">
          {shown.map((p) => {
            const cat = categories.find((c) => c.id === p.categoryId)
            return (
              <div key={p.key} className="flex items-center gap-3 px-4 py-3">
                <span className="w-6 shrink-0 text-center text-lg leading-none" aria-hidden="true">{categoryEmoji(cat?.id ?? 'other')}</span>
                <div className="min-w-0 flex-1">
                  <div className="truncate font-medium">{p.name}</div>
                  <div className="truncate text-xs text-muted-foreground">
                    {cat ? categoryName(cat, t) : ''} · {formatQuantity(p.lastQuantityMilli, locale)} {t(`units.${p.lastUnit}`, p.lastUnit)} · {t('products.bought', { count: p.purchaseCount })}
                    {p.lastPriceMinor !== null && p.currency && ` · ${formatMoney(p.lastPriceMinor, p.currency, locale)}`}
                  </div>
                  <div className="text-xs text-muted-foreground">{formatRelative(p.lastUsedAt, locale)}</div>
                </div>
                {lists.length > 0 && (
                  <DropdownMenu>
                    <DropdownMenuTrigger asChild>
                      <Button variant="outline" size="icon-lg" className="rounded-full" aria-label={t('products.addTo')}><Plus /></Button>
                    </DropdownMenuTrigger>
                    <DropdownMenuContent align="end">
                      <DropdownMenuLabel>{t('products.addTo')}</DropdownMenuLabel>
                      {lists.map((l) => <DropdownMenuItem key={l.id} onClick={() => reAdd(p, l.id)}>{l.name}</DropdownMenuItem>)}
                    </DropdownMenuContent>
                  </DropdownMenu>
                )}
              </div>
            )
          })}
        </div>
      </div>
    </>
  )
}
