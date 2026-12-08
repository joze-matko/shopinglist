import type { ButtonHTMLAttributes, ReactNode } from 'react'
import { cn } from '@/lib/utils'

/** Floating row of capsule actions just above the tab bar. Reserves its own height in the page flow. */
export function BottomToolbar({ children, className }: { children: ReactNode; className?: string }) {
  return (
    <>
      <div className="h-16" aria-hidden="true" />
      <div className="pointer-events-none fixed inset-x-0 bottom-[calc(var(--tabbar-h)+12px)] z-20 px-4">
        <div className={cn('mx-auto flex max-w-2xl items-center justify-end gap-2 [&>*]:pointer-events-auto', className)}>{children}</div>
      </div>
    </>
  )
}

/** Capsule action: `prominent` gets the brand gradient, otherwise frosted glass. */
export function ToolbarButton({ icon, children, className, prominent = false, ...props }: { icon?: ReactNode; prominent?: boolean } & ButtonHTMLAttributes<HTMLButtonElement>) {
  return (
    <button
      type="button"
      className={cn(
        'flex h-12 items-center gap-2 rounded-full px-5 text-[16px] font-semibold transition-all active:scale-[0.96] disabled:pointer-events-none disabled:opacity-40 [&_svg]:size-5',
        prominent ? 'bg-brand text-white shadow-glow' : 'glass shadow-float text-foreground',
        className,
      )}
      {...props}
    >
      {icon}
      {children}
    </button>
  )
}
