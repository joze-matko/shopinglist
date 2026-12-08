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
  // A list's own screen belongs to the Lists tab.
  const isListsTab = (to: string) => to === '/' && location.pathname.startsWith('/lists/')
  return (
    <div className="flex min-h-dvh flex-col">
      <SessionBanner />
      <main className={cn('flex-1', !hideNav && 'pb-[calc(var(--tabbar-h)+1.25rem)]')}>
        <Outlet />
      </main>
      {!hideNav && (
        <nav
          className="pointer-events-none fixed inset-x-0 bottom-0 z-30 px-4 pb-[max(env(safe-area-inset-bottom),12px)]"
          aria-label={t('nav.main')}
        >
          {/* Floating frosted capsule; the active tab sits on a brand-gradient pill. */}
          <div className="glass shadow-float pointer-events-auto mx-auto grid h-[62px] max-w-md grid-cols-4 gap-1 rounded-full p-1.5">
            {NAV.map(({ to, icon: Icon, label, end }) => (
              <NavLink
                key={to}
                to={to}
                end={end}
                className={({ isActive }) =>
                  cn(
                    'flex min-w-0 flex-col items-center justify-center gap-0.5 rounded-full text-[10.5px] font-semibold tracking-[0.01em] transition-[box-shadow,transform] duration-300 active:scale-95',
                    isActive || isListsTab(to) ? 'bg-brand text-white shadow-glow' : 'text-muted-foreground hover:text-foreground',
                  )
                }
              >
                {({ isActive }) => (
                  <>
                    <Icon className="size-[22px]" strokeWidth={isActive || isListsTab(to) ? 2.4 : 1.9} />
                    <span className="max-w-full truncate px-1">{t(label)}</span>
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
