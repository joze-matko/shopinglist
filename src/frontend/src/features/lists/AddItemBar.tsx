import { useMemo, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { History, Plus } from 'lucide-react'
import { toast } from 'sonner'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { addItem, LIMITS } from '@/data/repository'
import type { ShoppingItem } from '@/data/types'
import { useProducts } from '@/hooks/useData'
import { parseQuickAdd, formatQuantity } from '@/lib/quantity'
import { currentLocale } from '@/i18n'
import { frequentProducts, suggestProducts } from '@/features/products/suggestions'
import { cn } from '@/lib/utils'

/** Quick item input with local autocomplete. Never calls the API while typing. */
export function AddItemBar({ listId, items }: { listId: string; items: ShoppingItem[] }) {
  const { t } = useTranslation()
  const products = useProducts() ?? []
  const [text, setText] = useState('')
  const [focused, setFocused] = useState(false)
  const inputRef = useRef<HTMLInputElement>(null)
  const onList = useMemo(() => new Set(items.filter((i) => !i.isPurchased).map((i) => i.normalizedName)), [items])
  const parsed = parseQuickAdd(text)
  const suggestions = useMemo(() => (text.trim() ? suggestProducts(parsed.name, products, onList) : []), [text, parsed.name, products, onList])
  const frequent = useMemo(() => frequentProducts(products, onList, 10), [products, onList])
  const locale = currentLocale()

  const add = async (name: string, extra: { quantityMilli?: number | null; unit?: string | null } = {}) => {
    // Clear immediately so fast typing of the next item is never wiped by this add completing later.
    const submitted = text
    setText('')
    inputRef.current?.focus()
    try {
      await addItem(listId, { name, ...extra })
    } catch (e) {
      setText((current) => current || submitted) // give the text back unless the user already typed more
      if ((e as Error).message === 'limit_items') toast.error(t('items.limitReached', { max: LIMITS.itemsPerList }))
    }
  }

  const submit = (e: React.FormEvent) => {
    e.preventDefault()
    if (!parsed.name) return
    void add(parsed.name, { quantityMilli: parsed.quantityMilli, unit: parsed.unit })
  }

  return (
    <div className="relative">
      <form onSubmit={submit} className="flex gap-2">
        <Input
          ref={inputRef}
          value={text}
          onChange={(e) => setText(e.target.value)}
          onFocus={() => setFocused(true)}
          onBlur={() => setTimeout(() => setFocused(false), 150)}
          placeholder={t('items.addPlaceholder')}
          aria-label={t('items.add')}
          maxLength={LIMITS.itemName + 12}
          enterKeyHint="done"
          autoComplete="off"
          className="h-12 rounded-full border-0 bg-card pl-5 text-[17px] shadow-card focus-visible:ring-primary/30 dark:bg-card"
          data-testid="add-item-input"
        />
        <Button type="submit" size="icon-lg" className="size-12 shrink-0 rounded-full disabled:opacity-40" aria-label={t('items.add')} disabled={!parsed.name}>
          <Plus className="size-6" strokeWidth={2.6} />
        </Button>
      </form>
      {focused && suggestions.length > 0 && (
        <ul className="absolute inset-x-0 top-[3.6rem] z-30 overflow-hidden rounded-[20px] bg-popover shadow-float ring-1 ring-foreground/5" role="listbox">
          {suggestions.map((p) => (
            <li key={p.key}>
              <button
                type="button"
                onMouseDown={(e) => e.preventDefault()}
                onClick={() => add(p.name, { quantityMilli: parsed.quantityMilli ?? p.lastQuantityMilli, unit: parsed.unit ?? p.lastUnit })}
                className="flex w-full items-center gap-3 px-4 py-3 text-left hover:bg-muted active:bg-muted"
              >
                <History className="size-4 shrink-0 text-muted-foreground" />
                <span className="flex-1 truncate">{p.name}</span>
                <span className="text-xs text-muted-foreground">{formatQuantity(p.lastQuantityMilli, locale)} {t(`units.${p.lastUnit}`, p.lastUnit)}</span>
              </button>
            </li>
          ))}
        </ul>
      )}
      {focused && !text && frequent.length > 0 && (
        <div className="mt-2 flex flex-wrap gap-1.5">
          {frequent.map((p) => (
            <button
              key={p.key}
              type="button"
              onMouseDown={(e) => e.preventDefault()}
              onClick={() => add(p.name, { quantityMilli: p.lastQuantityMilli, unit: p.lastUnit })}
              className={cn('flex items-center gap-1 rounded-full bg-card px-3.5 py-2 text-sm font-medium shadow-card transition-transform active:scale-95')}
            >
              <Plus className="size-3.5 text-primary" strokeWidth={2.8} /> {p.name}
            </button>
          ))}
        </div>
      )}
    </div>
  )
}
