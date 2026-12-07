import type { ReactNode } from 'react'

/** iOS "content unavailable" style: large symbol, bold title, secondary description. */
export function EmptyState({ icon, title, description, action }: { icon: ReactNode; title: string; description?: string; action?: ReactNode }) {
  return (
    <div className="flex flex-col items-center justify-center gap-2 px-8 py-16 text-center">
      <div className="mb-2 text-6xl leading-none text-muted-foreground [&_svg]:size-14" aria-hidden="true">{icon}</div>
      <h2 className="text-[22px] leading-7 font-bold">{title}</h2>
      {description && <p className="max-w-xs text-[15px] leading-5 text-muted-foreground">{description}</p>}
      {action && <div className="mt-3">{action}</div>}
    </div>
  )
}
