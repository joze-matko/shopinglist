import { History, ListChecks, Package, Settings } from 'lucide-react'
import { NavLink, Outlet, useLocation } from 'react-router'
import { useTranslation } from 'react-i18next'
import { cn } from '@/lib/utils'
import { SessionBanner } from '@/features/auth/SessionBanner'
import { UpdatePrompt } from '@/features/pwa/UpdatePrompt'
import { RejectedOpsNotice } from '@/features/lists/RejectedOpsNotice'

const NAV = [
  { to: '/', icon: ListChecks, label: 'nav.lists', end: true },
  { to: '/products', icon: Package, label: 'nav.products', end: false },
  { to: '/history', icon: History, label: 'nav.history', end: false },
  { to: '/settings', icon: Settings, label: 'nav.settings', end: false },
]

/** Mobile app layout: content + bottom tab bar (hidden in shopping mode for focus). */
export function AppShell() {
  const { t } = useTranslation()
  const location = useLocation()
  const hideNav = location.pathname.endsWith('/shop')
  return (
    <div className="flex min-h-dvh flex-col bg-background">
      <SessionBanner />
      <main className={cn('flex-1', !hideNav && 'pb-[calc(49px+1rem+env(safe-area-inset-bottom))]')}>
        <Outlet />
      </main>
      {!hideNav && (
        <nav className="fixed inset-x-0 bottom-0 z-30 border-t-[0.5px] border-border bg-bar pb-[env(safe-area-inset-bottom)] backdrop-blur-xl backdrop-saturate-150" aria-label={t('nav.main')}>
          <div className="mx-auto grid h-[49px] max-w-2xl grid-cols-4">
            {NAV.map(({ to, icon: Icon, label, end }) => (
              <NavLink
                key={to}
                to={to}
                end={end}
                className={({ isActive }) =>
                  cn('flex flex-col items-center justify-center gap-[3px] pt-1 text-[10px] font-medium tracking-[0.01em] transition-colors active:opacity-60', isActive ? 'text-primary' : 'text-muted-foreground')
                }
              >
                {({ isActive }) => (
                  <>
                    <Icon className="size-[25px]" strokeWidth={isActive ? 2.3 : 1.8} />
                    {t(label)}
                  </>
                )}
              </NavLink>
            ))}
          </div>
        </nav>
      )}
      <UpdatePrompt />
      <RejectedOpsNotice />
    </div>
  )
}
