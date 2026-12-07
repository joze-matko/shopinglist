import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { AlertDialog, AlertDialogAction, AlertDialogCancel, AlertDialogContent, AlertDialogDescription, AlertDialogFooter, AlertDialogHeader, AlertDialogTitle } from '@/components/ui/alert-dialog'
import { AppDatabase, databaseNameFor, GUEST_ACCOUNT, deleteAccountDatabase } from '@/data/db'
import { importGuestData } from '@/data/repository'

/** After the first sign-in, offers to move lists created while signed out into the account. */
export function GuestImportDialog({ open, onDone }: { open: boolean; onDone: () => void }) {
  const { t } = useTranslation()
  const [count, setCount] = useState<number | null>(null)

  useEffect(() => {
    if (!open) return
    const guest = new AppDatabase(databaseNameFor(GUEST_ACCOUNT))
    guest.lists.count().then((c) => {
      guest.close()
      if (c === 0) onDone()
      else setCount(c)
    }).catch(() => onDone())
  }, [open, onDone])

  const run = async (doImport: boolean) => {
    if (doImport) {
      const guest = new AppDatabase(databaseNameFor(GUEST_ACCOUNT))
      await importGuestData(guest)
      guest.close()
      await deleteAccountDatabase(GUEST_ACCOUNT)
    }
    setCount(null)
    onDone()
  }

  return (
    <AlertDialog open={open && count !== null}>
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle>{t('auth.importTitle')}</AlertDialogTitle>
          <AlertDialogDescription>{t('auth.importDescription', { count: count ?? 0 })}</AlertDialogDescription>
        </AlertDialogHeader>
        <AlertDialogFooter>
          <AlertDialogCancel onClick={() => run(false)}>{t('auth.importSkip')}</AlertDialogCancel>
          <AlertDialogAction onClick={() => run(true)}>{t('auth.importConfirm')}</AlertDialogAction>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  )
}
