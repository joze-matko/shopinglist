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
    <div className={cn('flex items-center gap-1 bg-card transition-colors active:bg-muted/60', large ? 'min-h-16' : 'min-h-12')} data-testid="item-row" data-purchased={item.isPurchased}>
      <button
        type="button"
        role="checkbox"
        aria-checked={item.isPurchased}
        aria-label={item.isPurchased ? t('items.markUnpurchased', { name: item.name }) : t('items.markPurchased', { name: item.name })}
        disabled={readOnly}
        onClick={onToggle}
        className={cn('flex shrink-0 items-center justify-center self-stretch', large ? 'w-16' : 'w-13')}
      >
        <span
          className={cn(
            'flex items-center justify-center rounded-full transition-colors duration-200',
            large ? 'size-8' : 'size-6',
            item.isPurchased ? 'bg-success-gradient animate-pop text-success-foreground shadow-[0_4px_10px_-3px_var(--success)]' : 'border-2 border-muted-foreground/30 hover:border-success',
          )}
        >
          {item.isPurchased && <Check className={large ? 'size-5' : 'size-4'} strokeWidth={3.2} />}
        </span>
      </button>
      <button type="button" onClick={onOpen ?? onToggle} className="flex min-w-0 flex-1 items-center gap-2 self-stretch py-2 pr-3 text-left">
        <span className="min-w-0 flex-1">
          <span className={cn('block truncate', large ? 'text-lg font-medium' : 'text-[17px]', item.isPurchased && 'text-muted-foreground line-through decoration-muted-foreground/50')}>
            {item.priority === 1 && !item.isPurchased && <Flag className="mr-1 inline size-3.5 -translate-y-px fill-rose-500 text-rose-500" />}
            {item.name}
          </span>
          {item.note && (
            <span className="flex items-center gap-1 truncate text-xs text-muted-foreground"><StickyNote className="size-3 shrink-0" />{item.note}</span>
          )}
        </span>
        {showQty && (
          <span className={cn('shrink-0 tabular-nums text-muted-foreground', large ? 'text-base' : 'text-[15px]')}>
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
