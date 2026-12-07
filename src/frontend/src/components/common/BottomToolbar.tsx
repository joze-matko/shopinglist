import type { ButtonHTMLAttributes, ReactNode } from 'react'
import { cn } from '@/lib/utils'

/** iOS bottom toolbar, sitting just above the tab bar. Reserves its own height in the page flow. */
export function BottomToolbar({ children }: { children: ReactNode }) {
  return (
    <>
      <div className="h-12" aria-hidden="true" />
      <div className="fixed inset-x-0 bottom-[calc(49px+env(safe-area-inset-bottom))] z-20 border-t-[0.5px] border-border bg-bar backdrop-blur-xl backdrop-saturate-150">
        <div className="mx-auto flex h-12 max-w-2xl items-center justify-between gap-4 px-4">{children}</div>
      </div>
    </>
  )
}

/** Plain tinted toolbar button (iOS style: text + optional symbol, no background). */
export function ToolbarButton({ icon, children, className, ...props }: { icon?: ReactNode } & ButtonHTMLAttributes<HTMLButtonElement>) {
  return (
    <button
      type="button"
      className={cn('flex h-11 items-center gap-1.5 text-[17px] font-semibold text-primary transition-opacity active:opacity-40 disabled:opacity-30 [&_svg]:size-6', className)}
      {...props}
    >
      {icon}
      {children}
    </button>
  )
}
