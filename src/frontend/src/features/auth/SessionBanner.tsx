import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import { LogIn } from 'lucide-react'
import { authStore } from '@/auth/session'
import { useStore } from '@/lib/store'

/** Shown when the server session expired: local data stays usable, sync resumes after sign-in. */
export function SessionBanner() {
  const { t } = useTranslation()
  const auth = useStore(authStore)
  if (auth.status !== 'expired' || !navigator.onLine) return null
  return (
    <div className="bg-amber-100 pt-[env(safe-area-inset-top)] text-amber-900 dark:bg-amber-950 dark:text-amber-200">
      <Link to="/signin" className="mx-auto flex max-w-2xl items-center gap-2 px-4 py-2 text-sm">
        <LogIn className="size-4 shrink-0" />
        <span className="flex-1">{t('auth.sessionExpired')}</span>
        <span className="font-semibold underline">{t('auth.signIn')}</span>
      </Link>
    </div>
  )
}
