import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Moon, Sun } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { useTheme } from './theme'

const darkQuery = () => window.matchMedia('(prefers-color-scheme: dark)')

/** One-tap light/dark switch for the header. "System" stays available in Settings. */
export function ThemeToggle() {
  const { t } = useTranslation()
  const [theme, setTheme] = useTheme()
  const [systemDark, setSystemDark] = useState(() => darkQuery().matches)
  useEffect(() => {
    const q = darkQuery()
    const onChange = () => setSystemDark(q.matches)
    q.addEventListener('change', onChange)
    return () => q.removeEventListener('change', onChange)
  }, [])
  const dark = theme === 'dark' || (theme === 'system' && systemDark)
  return (
    <Button
      variant="ghost"
      size="icon-lg"
      className="rounded-full"
      aria-label={dark ? t('settings.toLight') : t('settings.toDark')}
      onClick={() => setTheme(dark ? 'light' : 'dark')}
    >
      {dark ? <Sun className="size-5 text-highlight" /> : <Moon className="size-5" />}
    </Button>
  )
}
