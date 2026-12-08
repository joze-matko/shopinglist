import { useEffect, useRef, useState, type ReactNode } from 'react'
import { ChevronLeft } from 'lucide-react'
import { useNavigate } from 'react-router'
import { useTranslation } from 'react-i18next'
import { cn } from '@/lib/utils'

/** Label of the screen a back target leads to (iOS shows the previous title next to the chevron). */
function useBackLabel(back: string | boolean | undefined): string {
  const { t } = useTranslation()
  if (back === '/') return t('nav.lists')
  if (back === '/settings') return t('settings.title')
  return t('common.back')
}

/**
 * iOS-style navigation bar. Top-level screens (no `back`) get a large title that collapses into the
 * translucent bar on scroll; pushed screens get a centred inline title and a "‹ Previous" back button.
 */
export function PageHeader({ title, back, actions, children, large = !back, eyebrow }: {
  title: ReactNode
  back?: string | boolean
  actions?: ReactNode
  children?: ReactNode
  large?: boolean
  /** Small line above the large title (e.g. today's date). */
  eyebrow?: ReactNode
}) {
  const navigate = useNavigate()
  const backLabel = useBackLabel(back)
  const sentinel = useRef<HTMLDivElement>(null)
  const [collapsed, setCollapsed] = useState(!large)

  useEffect(() => {
    if (!large || !sentinel.current) return
    const observer = new IntersectionObserver(([entry]) => setCollapsed(!entry!.isIntersecting), { rootMargin: '-56px 0px 0px 0px' })
    observer.observe(sentinel.current)
    return () => observer.disconnect()
  }, [large])

  return (
    <>
      <header
        className={cn(
          'sticky top-0 z-20 pt-[env(safe-area-inset-top)] transition-[background-color,border-color] duration-200',
          collapsed ? 'glass border-b-[0.5px] border-border/70' : 'border-b-[0.5px] border-transparent',
        )}
      >
        <div className="mx-auto grid h-12 max-w-2xl grid-cols-[minmax(0,1fr)_auto_minmax(0,1fr)] items-center gap-1 px-2">
          <div className="flex min-w-0 items-center">
            {back && (
              <button
                type="button"
                onClick={() => (typeof back === 'string' ? navigate(back) : navigate(-1))}
                className="flex h-9 min-w-0 items-center gap-0.5 rounded-full pr-3 pl-1.5 text-[16px] font-medium text-primary transition-transform active:scale-95 glass shadow-card"
              >
                <ChevronLeft className="size-6 shrink-0" strokeWidth={2.6} />
                <span className="truncate">{backLabel}</span>
              </button>
            )}
          </div>
          {large ? (
            <div aria-hidden={!collapsed} className={cn('max-w-[60vw] truncate text-[17px] font-semibold transition-opacity duration-200', collapsed ? 'opacity-100' : 'opacity-0')}>
              {title}
            </div>
          ) : (
            <h1 className="max-w-[60vw] truncate text-[17px] font-semibold">{title}</h1>
          )}
          <div className="flex min-w-0 items-center justify-end gap-0.5 text-primary">{actions}</div>
        </div>
        {children}
      </header>
      {large && (
        <div className="mx-auto max-w-2xl px-4 pt-1 pb-3">
          {eyebrow && <div className="mb-0.5 text-[13px] font-semibold tracking-[0.06em] text-muted-foreground uppercase">{eyebrow}</div>}
          <h1 className="text-[36px] leading-[42px] font-extrabold tracking-[-0.02em]">{title}</h1>
          <div ref={sentinel} className="h-px" />
        </div>
      )}
    </>
  )
}
