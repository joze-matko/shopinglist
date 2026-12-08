import type { ReactNode } from 'react'

/** "Nothing here yet": big symbol on a soft brand glow, bold title, secondary description. */
export function EmptyState({ icon, title, description, action }: { icon: ReactNode; title: string; description?: string; action?: ReactNode }) {
  return (
    <div className="flex flex-col items-center justify-center gap-2 px-8 py-14 text-center">
      <div className="relative mb-3" aria-hidden="true">
        <div className="bg-brand absolute inset-2 rounded-full opacity-35 blur-2xl" />
        <div className="relative flex size-24 items-center justify-center rounded-[32px] bg-card text-[52px] leading-none text-primary shadow-card [&_svg]:size-12">{icon}</div>
      </div>
      <h2 className="text-[22px] leading-7 font-bold tracking-tight">{title}</h2>
      {description && <p className="max-w-xs text-[15px] leading-5 text-muted-foreground">{description}</p>}
      {action && <div className="mt-4">{action}</div>}
    </div>
  )
}
