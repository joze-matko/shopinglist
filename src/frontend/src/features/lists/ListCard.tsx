import { useState } from 'react'
import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import { Archive, ArchiveRestore, ChevronRight, Copy, Ellipsis, Pencil, Star, Trash2, Users } from 'lucide-react'
import { toast } from 'sonner'
import { AppIcon } from '@/components/common/AppIcon'
import { ConfirmDialog } from '@/components/common/ConfirmDialog'
import { Button } from '@/components/ui/button'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuSeparator, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { deleteList, duplicateList, setFavourite, updateList } from '@/data/repository'
import type { ShoppingList } from '@/data/types'
import { ListFormDialog } from './ListFormDialog'

export function ListCard({ list, memberCount }: { list: ShoppingList; memberCount: number }) {
  const { t } = useTranslation()
  const [edit, setEdit] = useState(false)
  const [confirmDelete, setConfirmDelete] = useState(false)
  const total = list.itemCount
  const done = list.purchasedCount
  const pct = total === 0 ? 0 : Math.round((done / total) * 100)
  const canEdit = list.role !== 'viewer'
  const isOwner = list.role === 'owner'

  return (
    <div className="relative flex min-h-[60px] items-center gap-3 bg-card pr-2 pl-4 transition-colors active:bg-muted/60" data-testid="list-card">
      <Link to={`/lists/${list.id}`} className="absolute inset-0" aria-label={list.name} />
      <div className="flex size-8 shrink-0 items-center justify-center rounded-[8px] text-white" style={{ background: list.colour }}>
        <AppIcon name={list.icon} className="size-[18px]" />
      </div>
      <div className="min-w-0 flex-1 py-2">
        <div className="flex items-center gap-1.5">
          <span className="truncate text-[17px]">{list.name}</span>
          {list.isFavourite && <Star className="size-3.5 shrink-0 fill-highlight text-highlight" />}
          {memberCount > 1 && (
            <span className="flex shrink-0 items-center gap-0.5 text-[13px] text-muted-foreground">
              <Users className="size-3.5" />
              {memberCount}
            </span>
          )}
        </div>
        <div className="text-[13px] tabular-nums text-muted-foreground">
          {total === 0 ? t('lists.empty') : t('lists.progress', { done, total })}
        </div>
      </div>
      {total > 0 && <ProgressRing pct={pct} colour={list.colour} />}
      <DropdownMenu>
        <DropdownMenuTrigger asChild>
          <Button variant="ghost" size="icon" className="relative z-10 rounded-full text-primary" aria-label={t('common.more')}>
            <Ellipsis className="size-5" />
          </Button>
        </DropdownMenuTrigger>
        <DropdownMenuContent align="end">
          <DropdownMenuItem onClick={() => setFavourite(list, !list.isFavourite)}>
            <Star /> {list.isFavourite ? t('lists.unfavourite') : t('lists.favourite')}
          </DropdownMenuItem>
          {canEdit && (
            <DropdownMenuItem onClick={() => setEdit(true)}>
              <Pencil /> {t('lists.edit')}
            </DropdownMenuItem>
          )}
          <DropdownMenuItem
            onClick={async () => {
              await duplicateList(list, t('lists.copyOf', { name: list.name }), true)
              toast.success(t('lists.duplicated'))
            }}
          >
            <Copy /> {t('lists.duplicate')}
          </DropdownMenuItem>
          {canEdit && (
            <DropdownMenuItem onClick={() => updateList(list, { isArchived: !list.isArchived })}>
              {list.isArchived ? <ArchiveRestore /> : <Archive />} {list.isArchived ? t('lists.unarchive') : t('lists.archive')}
            </DropdownMenuItem>
          )}
          {isOwner && (
            <>
              <DropdownMenuSeparator />
              <DropdownMenuItem variant="destructive" onClick={() => setConfirmDelete(true)}>
                <Trash2 /> {t('common.delete')}
              </DropdownMenuItem>
            </>
          )}
        </DropdownMenuContent>
      </DropdownMenu>
      <ChevronRight className="size-4 shrink-0 text-muted-foreground/50" strokeWidth={2.5} />
      <ListFormDialog open={edit} onOpenChange={setEdit} list={list} />
      <ConfirmDialog
        open={confirmDelete}
        onOpenChange={setConfirmDelete}
        title={t('lists.deleteTitle', { name: list.name })}
        description={memberCount > 1 ? t('lists.deleteSharedWarning') : t('lists.deleteWarning')}
        confirmLabel={t('common.delete')}
        destructive
        onConfirm={() => deleteList(list)}
      />
    </div>
  )
}

/** Small Activity-style ring showing how much of the list is bought. */
function ProgressRing({ pct, colour }: { pct: number; colour: string }) {
  const r = 9
  const c = 2 * Math.PI * r
  return (
    <svg viewBox="0 0 24 24" className="size-6 shrink-0 -rotate-90" aria-hidden="true">
      <circle cx="12" cy="12" r={r} fill="none" strokeWidth="3" className="stroke-muted" />
      <circle cx="12" cy="12" r={r} fill="none" strokeWidth="3" strokeLinecap="round" stroke={colour} strokeDasharray={c} strokeDashoffset={c * (1 - pct / 100)} className="transition-[stroke-dashoffset] duration-500" />
    </svg>
  )
}
