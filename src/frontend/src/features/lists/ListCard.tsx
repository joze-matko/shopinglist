import { useState } from 'react'
import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import { Archive, ArchiveRestore, Copy, MoreVertical, Pencil, Star, Trash2, Users } from 'lucide-react'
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
    <div className="group relative flex items-center gap-3 rounded-2xl border border-border/70 bg-card p-3 shadow-xs transition-shadow hover:shadow-md" data-testid="list-card">
      <Link to={`/lists/${list.id}`} className="absolute inset-0 rounded-2xl" aria-label={list.name} />
      <div className="flex size-12 shrink-0 items-center justify-center rounded-xl text-white" style={{ background: list.colour }}>
        <AppIcon name={list.icon} className="size-6" />
      </div>
      <div className="min-w-0 flex-1">
        <div className="flex items-center gap-1.5">
          <span className="font-heading truncate text-lg font-semibold">{list.name}</span>
          {list.isFavourite && <Star className="size-3.5 shrink-0 fill-amber-400 text-amber-400" />}
          {memberCount > 1 && (
            <span className="flex shrink-0 items-center gap-0.5 text-xs text-muted-foreground">
              <Users className="size-3.5" />
              {memberCount}
            </span>
          )}
        </div>
        <div className="mt-1.5 flex items-center gap-2">
          <div className="h-1.5 flex-1 overflow-hidden rounded-full bg-muted">
            <div className="h-full rounded-full transition-[width] duration-500" style={{ width: `${pct}%`, background: list.colour }} />
          </div>
          <span className="shrink-0 text-xs tabular-nums text-muted-foreground">
            {total === 0 ? t('lists.empty') : t('lists.progress', { done, total })}
          </span>
        </div>
      </div>
      <DropdownMenu>
        <DropdownMenuTrigger asChild>
          <Button variant="ghost" size="icon-lg" className="relative z-10 rounded-full" aria-label={t('common.more')}>
            <MoreVertical className="size-5" />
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
