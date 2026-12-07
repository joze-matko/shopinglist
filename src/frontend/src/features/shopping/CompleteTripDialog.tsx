import { useEffect, useMemo, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { toast } from 'sonner'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { completeTrip } from '@/data/repository'
import type { ShoppingItem, ShoppingList } from '@/data/types'
import { formatMoney, minorToInput, parseMoney } from '@/lib/money'
import { formatQuantity } from '@/lib/quantity'
import { currentLocale } from '@/i18n'
import { cn } from '@/lib/utils'

/** Completes a shopping trip: optional actual prices, then removes or resets purchased items. */
export function CompleteTripDialog({ open, onOpenChange, list, items, onCompleted }: {
  open: boolean
  onOpenChange: (o: boolean) => void
  list: ShoppingList
  items: ShoppingItem[]
  onCompleted?: () => void
}) {
  const { t } = useTranslation()
  const locale = currentLocale()
  const [mode, setMode] = useState<'remove' | 'reset'>('remove')
  const [prices, setPrices] = useState<Record<string, string>>({})
  const [enterPrices, setEnterPrices] = useState(false)

  useEffect(() => {
    if (open) setPrices(Object.fromEntries(items.map((i) => [i.id, minorToInput(i.estimatedPriceMinor, list.currency)])))
  }, [open, items, list.currency])

  const parsed = useMemo(() => {
    const out: Record<string, number> = {}
    for (const [id, v] of Object.entries(prices)) {
      const m = parseMoney(v, list.currency)
      if (m !== null) out[id] = m
    }
    return out
  }, [prices, list.currency])
  const total = Object.values(parsed).reduce((a, b) => a + b, 0)

  const submit = async () => {
    await completeTrip(list, { mode, prices: enterPrices ? parsed : {} })
    onOpenChange(false)
    toast.success(t('trip.completed', { count: items.length }))
    onCompleted?.()
  }

  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className="max-h-[90dvh] overflow-y-auto sm:max-w-md">
        <DialogHeader>
          <DialogTitle>{t('trip.complete')}</DialogTitle>
          <DialogDescription>{t('trip.summary', { count: items.length })}</DialogDescription>
        </DialogHeader>
        <div className="grid gap-2">
          {(['remove', 'reset'] as const).map((m) => (
            <button key={m} type="button" onClick={() => setMode(m)} className={cn('rounded-xl border p-3 text-left text-sm transition-colors', mode === m ? 'border-primary bg-primary/8' : 'hover:bg-muted')}>
              <div className="font-medium">{t(`trip.mode.${m}`)}</div>
              <div className="text-muted-foreground">{t(`trip.mode.${m}Description`)}</div>
            </button>
          ))}
        </div>
        <label className="flex items-center gap-2 text-sm font-medium">
          <input type="checkbox" className="size-4 accent-[var(--primary)]" checked={enterPrices} onChange={(e) => setEnterPrices(e.target.checked)} />
          {t('trip.enterPrices')}
        </label>
        {enterPrices && (
          <div className="grid gap-2">
            {items.map((i) => (
              <div key={i.id} className="flex items-center gap-2">
                <Label htmlFor={`price-${i.id}`} className="min-w-0 flex-1 truncate font-normal">
                  {i.name} <span className="text-muted-foreground">· {formatQuantity(i.quantityMilli, locale)} {t(`units.${i.unit}`, i.unit)}</span>
                </Label>
                <Input id={`price-${i.id}`} inputMode="decimal" className="h-10 w-24 text-right" placeholder="0,00" value={prices[i.id] ?? ''} onChange={(e) => setPrices((p) => ({ ...p, [i.id]: e.target.value }))} />
              </div>
            ))}
            <div className="flex justify-between border-t pt-2 font-semibold">
              <span>{t('trip.total')}</span>
              <span>{formatMoney(total, list.currency, locale)}</span>
            </div>
          </div>
        )}
        <DialogFooter>
          <Button size="lg" className="h-11 w-full text-base" onClick={submit}>{t('trip.confirm')}</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
