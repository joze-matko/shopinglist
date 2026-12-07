import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { ArrowDown, ArrowUp, Plus, Trash2 } from 'lucide-react'
import { PageHeader } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { useCategories } from '@/hooks/useData'
import { DEFAULT_CATEGORIES, LIST_COLOURS, categoryEmoji } from '@/data/categories'
import type { Category } from '@/data/types'
import { newId } from '@/lib/ids'
import { categoryName } from './categoryName'
import { saveCategories } from './preferencesSync'

const MAX_CATEGORIES = 40

/** Custom categories and their order (order = typical walking route through the store). */
export function CategoriesPage() {
  const { t } = useTranslation()
  const categories = useCategories()
  const [name, setName] = useState('')

  const persist = (next: Category[]) => void saveCategories(next.map((c, i) => ({ ...c, order: i })))
  const move = (idx: number, dir: -1 | 1) => {
    const next = [...categories]
    const [c] = next.splice(idx, 1)
    next.splice(idx + dir, 0, c!)
    persist(next)
  }
  const add = (e: React.FormEvent) => {
    e.preventDefault()
    if (!name.trim() || categories.length >= MAX_CATEGORIES) return
    persist([...categories, { id: `c-${newId().slice(0, 8)}`, labelKey: null, name: name.trim().slice(0, 40), icon: 'tag', colour: LIST_COLOURS[categories.length % LIST_COLOURS.length]!, order: categories.length, isCustom: true }])
    setName('')
  }

  return (
    <>
      <PageHeader title={t('categories.title')} back="/settings" />
      <div className="mx-auto grid max-w-2xl gap-4 px-4 py-4">
        <p className="text-sm text-muted-foreground">{t('categories.description')}</p>
        <form onSubmit={add} className="flex gap-2">
          <Input value={name} onChange={(e) => setName(e.target.value)} maxLength={40} placeholder={t('categories.newPlaceholder')} className="h-11" />
          <Button type="submit" size="lg" className="h-11" disabled={!name.trim()}><Plus /> {t('common.add')}</Button>
        </form>
        <div className="divide-y rounded-2xl border bg-card">
          {categories.map((c, i) => (
            <div key={c.id} className="flex items-center gap-2 px-3 py-2">
              <span className="w-6 text-center text-lg leading-none" aria-hidden="true">{categoryEmoji(c.id)}</span>
              <span className="flex-1 text-sm">{categoryName(c, t)}</span>
              <Button variant="ghost" size="icon" aria-label={t('categories.up')} disabled={i === 0} onClick={() => move(i, -1)}><ArrowUp /></Button>
              <Button variant="ghost" size="icon" aria-label={t('categories.down')} disabled={i === categories.length - 1} onClick={() => move(i, 1)}><ArrowDown /></Button>
              {c.isCustom && <Button variant="ghost" size="icon" aria-label={t('common.delete')} onClick={() => persist(categories.filter((x) => x.id !== c.id))}><Trash2 /></Button>}
            </div>
          ))}
        </div>
        <Button variant="outline" onClick={() => persist([...DEFAULT_CATEGORIES, ...categories.filter((c) => c.isCustom)])}>{t('categories.reset')}</Button>
      </div>
    </>
  )
}
