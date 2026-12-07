import type { ReactNode } from 'react'

export function EmptyState({ icon, title, description, action }: { icon: ReactNode; title: string; description?: string; action?: ReactNode }) {
  return (
    <div className="flex flex-col items-center justify-center gap-3 px-6 py-16 text-center">
      <div className="flex size-20 items-center justify-center rounded-full bg-highlight/25 text-4xl text-primary ring-8 ring-highlight/10 [&_svg]:size-9" aria-hidden="true">{icon}</div>
      <h2 className="text-xl font-semibold">{title}</h2>
      {description && <p className="max-w-xs text-sm text-muted-foreground">{description}</p>}
      {action}
    </div>
  )
}
