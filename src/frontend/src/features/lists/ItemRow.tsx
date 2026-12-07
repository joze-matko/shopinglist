import { useTranslation } from 'react-i18next'
import { Check, Flag, StickyNote } from 'lucide-react'
import type { ShoppingItem } from '@/data/types'
import { formatQuantity } from '@/lib/quantity'
import { formatMoney } from '@/lib/money'
import { currentLocale } from '@/i18n'
import { cn } from '@/lib/utils'

export function ItemRow({ item, currency, onToggle, onOpen, large = false, readOnly = false }: {
  item: ShoppingItem
  currency: string
  onToggle: () => void
  onOpen?: () => void
  large?: boolean
  readOnly?: boolean
}) {
  const { t } = useTranslation()
  const locale = currentLocale()
  const showQty = !(item.quantityMilli === 1000 && item.unit === 'pcs')
  return (
    <div className={cn('flex items-center gap-1 rounded-xl bg-card transition-colors', large ? 'min-h-16' : 'min-h-13', item.isPurchased && 'bg-transparent')} data-testid="item-row" data-purchased={item.isPurchased}>
      <button
        type="button"
        role="checkbox"
        aria-checked={item.isPurchased}
        aria-label={item.isPurchased ? t('items.markUnpurchased', { name: item.name }) : t('items.markPurchased', { name: item.name })}
        disabled={readOnly}
        onClick={onToggle}
        className={cn('flex shrink-0 items-center justify-center self-stretch', large ? 'w-16' : 'w-13')}
      >
        <span className={cn('flex items-center justify-center rounded-full border-2 transition-all', large ? 'size-8' : 'size-6', item.isPurchased ? 'border-success bg-success text-success-foreground scale-95' : 'border-muted-foreground/40 hover:border-success/70')}>
          {item.isPurchased && <Check className={large ? 'size-5' : 'size-4'} strokeWidth={3} />}
        </span>
      </button>
      <button type="button" onClick={onOpen ?? onToggle} className="flex min-w-0 flex-1 items-center gap-2 self-stretch py-2 pr-3 text-left">
        <span className="min-w-0 flex-1">
          <span className={cn('block truncate', large ? 'text-lg font-medium' : 'text-base', item.isPurchased && 'text-muted-foreground line-through decoration-2')}>
            {item.priority === 1 && !item.isPurchased && <Flag className="mr-1 inline size-3.5 -translate-y-px fill-rose-500 text-rose-500" />}
            {item.name}
          </span>
          {item.note && (
            <span className="flex items-center gap-1 truncate text-xs text-muted-foreground"><StickyNote className="size-3 shrink-0" />{item.note}</span>
          )}
        </span>
        {showQty && (
          <span className={cn('shrink-0 rounded-md bg-muted px-2 py-0.5 tabular-nums text-muted-foreground', large ? 'text-base' : 'text-sm')}>
            {formatQuantity(item.quantityMilli, locale)} {t(`units.${item.unit}`, item.unit)}
          </span>
        )}
        {item.estimatedPriceMinor !== null && !large && (
          <span className="shrink-0 text-xs tabular-nums text-muted-foreground">{formatMoney(item.estimatedPriceMinor, currency, locale)}</span>
        )}
      </button>
    </div>
  )
}
