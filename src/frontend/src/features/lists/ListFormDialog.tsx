import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router'
import { useLiveQuery } from 'dexie-react-hooks'
import { Check } from 'lucide-react'
import { Dialog, DialogContent, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { AppIcon } from '@/components/common/AppIcon'
import { LIST_COLOURS, LIST_ICONS, listColour } from '@/data/categories'
import { createList, LIMITS, updateList } from '@/data/repository'
import type { ShoppingList } from '@/data/types'
import { getDb } from '@/data/db'
import { useAccountKey } from '@/hooks/useData'
import { cn } from '@/lib/utils'

const CURRENCIES = ['EUR', 'USD', 'GBP', 'CHF']

export function ListFormDialog({ open, onOpenChange, list }: { open: boolean; onOpenChange: (o: boolean) => void; list?: ShoppingList }) {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const key = useAccountKey()
  const households = useLiveQuery(() => getDb().households.toArray(), [key]) ?? []
  const [name, setName] = useState('')
  const [colour, setColour] = useState(LIST_COLOURS[0]!)
  const [icon, setIcon] = useState('shopping-basket')
  const [householdId, setHouseholdId] = useState<string>('personal')
  const [currency, setCurrency] = useState('EUR')

  useEffect(() => {
    if (!open) return
    setName(list?.name ?? '')
    setColour(list ? listColour(list.colour) : LIST_COLOURS[0]!)
    setIcon(list?.icon ?? 'shopping-basket')
    setHouseholdId(list?.householdId ?? 'personal')
    setCurrency(list?.currency ?? 'EUR')
  }, [open, list])

  const submit = async (e: React.FormEvent) => {
    e.preventDefault()
    if (!name.trim()) return
    if (list) {
      await updateList(list, { name, colour, icon, currency })
      onOpenChange(false)
    } else {
      const id = await createList({ name, colour, icon, currency, householdId: householdId === 'personal' ? null : householdId })
      onOpenChange(false)
      navigate(`/lists/${id}`)
    }
  }

  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className="sm:max-w-md">
        <form onSubmit={submit} className="grid gap-5">
          <DialogHeader>
            <DialogTitle>{list ? t('lists.edit') : t('lists.new')}</DialogTitle>
          </DialogHeader>
          <div className="grid gap-2">
            <Label htmlFor="list-name">{t('lists.name')}</Label>
            <Input id="list-name" autoFocus value={name} maxLength={LIMITS.listName} placeholder={t('lists.namePlaceholder')} onChange={(e) => setName(e.target.value)} className="h-11 text-base" />
          </div>
          <div className="grid gap-2">
            <Label>{t('lists.colour')}</Label>
            <div className="flex flex-wrap gap-2">
              {LIST_COLOURS.map((c) => (
                <button key={c} type="button" aria-label={c} onClick={() => setColour(c)} className="flex size-9 items-center justify-center rounded-full ring-offset-2 ring-offset-background transition-transform active:scale-95" style={{ background: c, boxShadow: colour === c ? `0 0 0 2px var(--background), 0 0 0 4px ${c}` : undefined }}>
                  {colour === c && <Check className="size-4 text-white" />}
                </button>
              ))}
            </div>
          </div>
          <div className="grid gap-2">
            <Label>{t('lists.icon')}</Label>
            <div className="grid grid-cols-5 gap-2">
              {LIST_ICONS.map((i) => (
                <button key={i} type="button" aria-label={i} onClick={() => setIcon(i)} className={cn('flex h-11 items-center justify-center rounded-xl border transition-colors', icon === i ? 'border-primary bg-primary/10 text-primary' : 'border-border text-muted-foreground hover:bg-muted')}>
                  <AppIcon name={i} className="size-5" />
                </button>
              ))}
            </div>
          </div>
          <div className="grid grid-cols-2 gap-3">
            {!list && households.length > 0 && (
              <div className="grid gap-2">
                <Label>{t('lists.owner')}</Label>
                <Select value={householdId} onValueChange={setHouseholdId}>
                  <SelectTrigger className="w-full"><SelectValue /></SelectTrigger>
                  <SelectContent>
                    <SelectItem value="personal">{t('lists.personal')}</SelectItem>
                    {households.map((h) => <SelectItem key={h.id} value={h.id}>{h.name}</SelectItem>)}
                  </SelectContent>
                </Select>
              </div>
            )}
            <div className="grid gap-2">
              <Label>{t('lists.currency')}</Label>
              <Select value={currency} onValueChange={setCurrency}>
                <SelectTrigger className="w-full"><SelectValue /></SelectTrigger>
                <SelectContent>{CURRENCIES.map((c) => <SelectItem key={c} value={c}>{c}</SelectItem>)}</SelectContent>
              </Select>
            </div>
          </div>
          <DialogFooter>
            <Button type="submit" size="lg" className="h-11 w-full text-base" disabled={!name.trim()}>
              {list ? t('common.save') : t('lists.create')}
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
