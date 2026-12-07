import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Flag, Trash2 } from 'lucide-react'
import { toast } from 'sonner'
import { Sheet, SheetContent, SheetFooter, SheetHeader, SheetTitle } from '@/components/ui/sheet'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Textarea } from '@/components/ui/textarea'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { deleteItem, LIMITS, restoreItem, updateItem } from '@/data/repository'
import type { ShoppingItem } from '@/data/types'
import { useCategories } from '@/hooks/useData'
import { UNITS, parseQuantity, fromMilli } from '@/lib/quantity'
import { minorToInput, parseMoney } from '@/lib/money'
import { categoryName } from '@/features/settings/categoryName'
import { cn } from '@/lib/utils'

export function ItemEditSheet({ item, currency, onClose, readOnly }: { item: ShoppingItem | null; currency: string; onClose: () => void; readOnly: boolean }) {
  const { t } = useTranslation()
  const categories = useCategories()
  const [name, setName] = useState('')
  const [qty, setQty] = useState('')
  const [unit, setUnit] = useState('pcs')
  const [categoryId, setCategoryId] = useState('other')
  const [note, setNote] = useState('')
  const [price, setPrice] = useState('')
  const [priority, setPriority] = useState<0 | 1>(0)

  useEffect(() => {
    if (!item) return
    setName(item.name)
    setQty(String(fromMilli(item.quantityMilli)))
    setUnit(item.unit)
    setCategoryId(item.categoryId)
    setNote(item.note)
    setPrice(minorToInput(item.estimatedPriceMinor, currency))
    setPriority(item.priority)
  }, [item, currency])

  const qtyMilli = parseQuantity(qty)
  const priceMinor = price.trim() === '' ? null : parseMoney(price, currency)
  const valid = name.trim().length > 0 && qtyMilli !== null && (price.trim() === '' || priceMinor !== null)

  const save = async (e: React.FormEvent) => {
    e.preventDefault()
    if (!item || !valid) return
    await updateItem(item, { name, quantityMilli: qtyMilli!, unit, categoryId, note, priority, estimatedPriceMinor: priceMinor })
    onClose()
  }

  const remove = async () => {
    if (!item) return
    const copy = item
    await deleteItem(item)
    onClose()
    toast(t('items.deleted', { name: copy.name }), { action: { label: t('common.undo'), onClick: () => void restoreItem(copy) } })
  }

  const unitOptions = UNITS.includes(unit as (typeof UNITS)[number]) ? UNITS : [...UNITS, unit]

  return (
    <Sheet open={item !== null} onOpenChange={(o) => !o && onClose()}>
      <SheetContent side="bottom" className="max-h-[92dvh] overflow-y-auto rounded-t-3xl pb-[env(safe-area-inset-bottom)]">
        <form onSubmit={save} className="mx-auto grid w-full max-w-lg gap-4 px-4 pb-4">
          <SheetHeader className="px-0">
            <SheetTitle>{readOnly ? item?.name : t('items.edit')}</SheetTitle>
          </SheetHeader>
          <fieldset disabled={readOnly} className="grid gap-4">
            <div className="grid gap-2">
              <Label htmlFor="item-name">{t('items.name')}</Label>
              <Input id="item-name" value={name} maxLength={LIMITS.itemName} onChange={(e) => setName(e.target.value)} className="h-11 text-base" />
            </div>
            <div className="grid grid-cols-2 gap-3">
              <div className="grid gap-2">
                <Label htmlFor="item-qty">{t('items.quantity')}</Label>
                <Input id="item-qty" inputMode="decimal" value={qty} onChange={(e) => setQty(e.target.value)} aria-invalid={qtyMilli === null} className="h-11 text-base" />
              </div>
              <div className="grid gap-2">
                <Label>{t('items.unit')}</Label>
                <Select value={unit} onValueChange={setUnit}>
                  <SelectTrigger className="h-11! w-full"><SelectValue /></SelectTrigger>
                  <SelectContent>{unitOptions.map((u) => <SelectItem key={u} value={u}>{t(`units.${u}`, u)}</SelectItem>)}</SelectContent>
                </Select>
              </div>
            </div>
            <div className="grid grid-cols-2 gap-3">
              <div className="grid gap-2">
                <Label>{t('items.category')}</Label>
                <Select value={categoryId} onValueChange={setCategoryId}>
                  <SelectTrigger className="h-11! w-full"><SelectValue /></SelectTrigger>
                  <SelectContent>{categories.map((c) => <SelectItem key={c.id} value={c.id}>{categoryName(c, t)}</SelectItem>)}</SelectContent>
                </Select>
              </div>
              <div className="grid gap-2">
                <Label htmlFor="item-price">{t('items.estimatedPrice', { currency })}</Label>
                <Input id="item-price" inputMode="decimal" value={price} onChange={(e) => setPrice(e.target.value)} aria-invalid={price.trim() !== '' && priceMinor === null} className="h-11 text-base" />
              </div>
            </div>
            <div className="grid gap-2">
              <Label htmlFor="item-note">{t('items.note')}</Label>
              <Textarea id="item-note" value={note} maxLength={LIMITS.note} rows={2} onChange={(e) => setNote(e.target.value)} className="text-base" />
            </div>
            <button type="button" onClick={() => setPriority(priority === 1 ? 0 : 1)} className={cn('flex h-11 items-center gap-2 rounded-xl border px-3 text-sm font-medium transition-colors', priority === 1 ? 'border-rose-300 bg-rose-50 text-rose-700 dark:border-rose-900 dark:bg-rose-950 dark:text-rose-300' : 'text-muted-foreground')}>
              <Flag className={cn('size-4', priority === 1 && 'fill-current')} /> {t('items.important')}
            </button>
          </fieldset>
          {!readOnly && (
            <SheetFooter className="flex-row gap-2 px-0">
              <Button type="button" variant="destructive" size="lg" className="h-11" onClick={remove} aria-label={t('common.delete')}>
                <Trash2 />
              </Button>
              <Button type="submit" size="lg" className="h-11 flex-1 text-base" disabled={!valid}>{t('common.save')}</Button>
            </SheetFooter>
          )}
        </form>
      </SheetContent>
    </Sheet>
  )
}
