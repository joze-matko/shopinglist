import { useTranslation } from 'react-i18next'
import { CheckCircle2, Download } from 'lucide-react'
import { PageHeader } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { useStore } from '@/lib/store'
import { platform } from '@/platform'
import { installPromptStore, promptInstall } from './installPrompt'

export function InstallPage() {
  const { t } = useTranslation()
  const prompt = useStore(installPromptStore)
  const info = platform.device()
  return (
    <>
      <PageHeader title={t('install.title')} back="/settings" />
      <div className="mx-auto grid max-w-2xl gap-4 px-4 py-4 text-sm">
        {info.isStandalone ? (
          <p className="flex items-center gap-2 rounded-2xl bg-primary/10 p-4 font-medium text-primary"><CheckCircle2 /> {t('install.installed')}</p>
        ) : prompt ? (
          <Button size="lg" className="h-12" onClick={() => void promptInstall()}><Download /> {t('install.install')}</Button>
        ) : null}
        <section className="rounded-[20px] bg-card shadow-card p-4">
          <h2 className="mb-2 font-semibold">iPhone / iPad (Safari)</h2>
          <ol className="list-decimal space-y-1 pl-5 text-muted-foreground">
            <li>{t('install.ios1')}</li>
            <li>{t('install.ios2')}</li>
            <li>{t('install.ios3')}</li>
          </ol>
        </section>
        <section className="rounded-[20px] bg-card shadow-card p-4">
          <h2 className="mb-2 font-semibold">Android (Chrome, Edge, Samsung Internet)</h2>
          <ol className="list-decimal space-y-1 pl-5 text-muted-foreground">
            <li>{t('install.android1')}</li>
            <li>{t('install.android2')}</li>
          </ol>
        </section>
        <section className="rounded-[20px] bg-card shadow-card p-4">
          <h2 className="mb-2 font-semibold">{t('install.desktop')}</h2>
          <p className="text-muted-foreground">{t('install.desktop1')}</p>
        </section>
      </div>
    </>
  )
}
