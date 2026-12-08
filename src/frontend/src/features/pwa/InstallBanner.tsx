import { useState } from 'react'
import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import { Download, X } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { useStore } from '@/lib/store'
import { platform } from '@/platform'
import { installPromptStore, promptInstall } from './installPrompt'

const DISMISS_KEY = 'sl.installDismissed'

export function InstallBanner() {
  const { t } = useTranslation()
  const prompt = useStore(installPromptStore)
  const [dismissed, setDismissed] = useState(() => localStorage.getItem(DISMISS_KEY) === '1')
  const info = platform.device()
  if (dismissed || info.isStandalone) return null
  if (!prompt && !info.isIos) return null
  const dismiss = () => {
    localStorage.setItem(DISMISS_KEY, '1')
    setDismissed(true)
  }
  return (
    <div className="flex items-center gap-3 rounded-[20px] bg-card p-3 shadow-card ring-1 ring-primary/20">
      <Download className="size-5 shrink-0 text-primary" />
      <div className="flex-1 text-sm">
        <div className="font-medium">{t('install.bannerTitle')}</div>
        <div className="text-muted-foreground">{t('install.bannerDescription')}</div>
      </div>
      {prompt ? <Button size="sm" onClick={() => void promptInstall()}>{t('install.install')}</Button> : <Button size="sm" variant="outline" asChild><Link to="/settings/install">{t('install.how')}</Link></Button>}
      <Button variant="ghost" size="icon-sm" aria-label={t('common.close')} onClick={dismiss}><X /></Button>
    </div>
  )
}
