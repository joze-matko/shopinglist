import type { ReactNode } from 'react'
import { ChevronLeft } from 'lucide-react'
import { useNavigate } from 'react-router'
import { useTranslation } from 'react-i18next'
import { Button } from '@/components/ui/button'

/** Sticky top bar that respects the safe-area inset (notch). */
export function PageHeader({ title, back, actions, children }: { title: ReactNode; back?: string | boolean; actions?: ReactNode; children?: ReactNode }) {
  const navigate = useNavigate()
  const { t } = useTranslation()
  return (
    <header className="sticky top-0 z-20 border-b border-border/60 bg-background/85 pt-[env(safe-area-inset-top)] backdrop-blur-xl">
      <div className="mx-auto flex h-14 max-w-2xl items-center gap-1 px-2">
        {back && (
          <Button variant="ghost" size="icon-lg" className="rounded-full" aria-label={t('common.back')} onClick={() => (typeof back === 'string' ? navigate(back) : navigate(-1))}>
            <ChevronLeft className="size-6" />
          </Button>
        )}
        <h1 className={`min-w-0 flex-1 truncate text-lg font-semibold ${back ? '' : 'pl-2'}`}>{title}</h1>
        <div className="flex items-center gap-0.5">{actions}</div>
      </div>
      {children}
    </header>
  )
}
