import { useState } from 'react'
import { Link, useNavigate } from 'react-router'
import { useTranslation } from 'react-i18next'
import { Bell, ChevronRight, Download, FileText, Home, Languages, LogIn, LogOut, Moon, Shield, Smartphone, Tags, Trash2, UserRound } from 'lucide-react'
import { toast } from 'sonner'
import { PageHeader } from '@/components/common/PageHeader'
import { SyncIndicator } from '@/components/common/SyncIndicator'
import { ConfirmDialog } from '@/components/common/ConfirmDialog'
import { Button } from '@/components/ui/button'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { authStore, forgetAccountLocally, signOut } from '@/auth/session'
import { disableGoogleAutoSelect } from '@/auth/google'
import { useStore } from '@/lib/store'
import { useTheme, type Theme } from '@/app/theme'
import { LANGUAGES } from '@/i18n'
import { usePendingOpsCount } from '@/hooks/useData'
import { api } from '@/sync/endpoints'
import { syncStatus } from '@/sync/engine'
import { saveLanguage } from './preferencesSync'
import { disablePush } from './push'

export function SettingsPage() {
  const { t, i18n } = useTranslation()
  const navigate = useNavigate()
  const auth = useStore(authStore)
  const sync = useStore(syncStatus)
  const [theme, setTheme] = useTheme()
  const pending = usePendingOpsCount()
  const [confirmSignOut, setConfirmSignOut] = useState(false)
  const [confirmDelete, setConfirmDelete] = useState(false)
  const account = auth.account

  const doSignOut = async () => {
    await disablePush().catch(() => undefined)
    await disableGoogleAutoSelect()
    await signOut()
    navigate('/')
  }

  const doExport = async () => {
    try {
      const data = await api.exportMe()
      const blob = new Blob([JSON.stringify(data, null, 2)], { type: 'application/json' })
      const a = document.createElement('a')
      a.href = URL.createObjectURL(blob)
      a.download = `shopping-list-export-${new Date().toISOString().slice(0, 10)}.json`
      a.click()
      URL.revokeObjectURL(a.href)
    } catch {
      toast.error(t('errors.generic'))
    }
  }

  const doDelete = async () => {
    try {
      await api.deleteMe()
      await forgetAccountLocally()
      toast.success(t('settings.deleted'))
      navigate('/')
    } catch {
      toast.error(t('errors.generic'))
    }
  }

  return (
    <>
      <PageHeader title={t('settings.title')} actions={<SyncIndicator />} />
      <div className="mx-auto grid max-w-2xl gap-6 px-4 py-4">
        <section className="grid gap-2">
          <h2 className="px-1 text-sm font-medium text-muted-foreground">{t('settings.account')}</h2>
          <div className="overflow-hidden rounded-2xl border bg-card">
            {account ? (
              <div className="flex items-center gap-3 p-4">
                <span className="flex size-12 items-center justify-center rounded-full bg-primary/15 text-lg font-semibold text-primary">{account.displayName.slice(0, 1).toUpperCase()}</span>
                <div className="min-w-0 flex-1">
                  <div className="truncate font-semibold">{account.displayName}</div>
                  <div className="truncate text-sm text-muted-foreground">{account.email}</div>
                  <div className="text-xs text-muted-foreground">{t(`sync.state.${sync.state}`)}{pending > 0 && ` · ${t('sync.pending', { count: pending })}`}</div>
                </div>
              </div>
            ) : (
              <Link to="/signin" className="flex items-center gap-3 p-4">
                <span className="flex size-12 items-center justify-center rounded-full bg-muted"><UserRound className="size-6" /></span>
                <div className="flex-1">
                  <div className="font-semibold">{t('settings.guestTitle')}</div>
                  <div className="text-sm text-muted-foreground">{t('settings.guestDescription')}</div>
                </div>
                <LogIn className="size-5 text-primary" />
              </Link>
            )}
            {account && (
              <div className="divide-y border-t">
                <NavRow to="/settings/households" icon={<Home />} label={t('households.title')} />
                <NavRow to="/settings/notifications" icon={<Bell />} label={t('notifications.title')} />
                {account.isAdmin && <NavRow to="/admin" icon={<Shield />} label={t('admin.title')} />}
              </div>
            )}
          </div>
        </section>

        <section className="grid gap-2">
          <h2 className="px-1 text-sm font-medium text-muted-foreground">{t('settings.preferences')}</h2>
          <div className="divide-y overflow-hidden rounded-2xl border bg-card">
            <div className="flex min-h-14 items-center gap-3 px-4">
              <Languages className="size-5 text-muted-foreground" />
              <span className="flex-1 text-sm">{t('settings.language')}</span>
              <Select value={i18n.resolvedLanguage} onValueChange={(v) => void saveLanguage(v)}>
                <SelectTrigger className="w-40"><SelectValue /></SelectTrigger>
                <SelectContent>{LANGUAGES.map((l) => <SelectItem key={l.code} value={l.code}>{l.label}{!l.complete && ' (beta)'}</SelectItem>)}</SelectContent>
              </Select>
            </div>
            <div className="flex min-h-14 items-center gap-3 px-4">
              <Moon className="size-5 text-muted-foreground" />
              <span className="flex-1 text-sm">{t('settings.theme')}</span>
              <Select value={theme} onValueChange={(v) => setTheme(v as Theme)}>
                <SelectTrigger className="w-40"><SelectValue /></SelectTrigger>
                <SelectContent>
                  <SelectItem value="system">{t('settings.themes.system')}</SelectItem>
                  <SelectItem value="light">{t('settings.themes.light')}</SelectItem>
                  <SelectItem value="dark">{t('settings.themes.dark')}</SelectItem>
                </SelectContent>
              </Select>
            </div>
            <NavRow to="/settings/categories" icon={<Tags />} label={t('categories.title')} />
            <NavRow to="/settings/install" icon={<Smartphone />} label={t('install.title')} />
          </div>
        </section>

        <section className="grid gap-2">
          <h2 className="px-1 text-sm font-medium text-muted-foreground">{t('settings.about')}</h2>
          <div className="divide-y overflow-hidden rounded-2xl border bg-card">
            <NavRow to="/privacy" icon={<Shield />} label={t('legal.privacy')} />
            <NavRow to="/terms" icon={<FileText />} label={t('legal.terms')} />
          </div>
          <p className="px-1 text-xs text-muted-foreground">{t('settings.version', { version: __APP_VERSION__ })}</p>
        </section>

        {account && (
          <section className="grid gap-2">
            <Button variant="outline" size="lg" className="h-11 justify-start" onClick={doExport}><Download /> {t('settings.export')}</Button>
            <Button variant="outline" size="lg" className="h-11 justify-start" onClick={() => setConfirmSignOut(true)}><LogOut /> {t('auth.signOut')}</Button>
            <Button variant="destructive" size="lg" className="h-11 justify-start" onClick={() => setConfirmDelete(true)}><Trash2 /> {t('settings.deleteAccount')}</Button>
          </section>
        )}
      </div>
      <ConfirmDialog
        open={confirmSignOut}
        onOpenChange={setConfirmSignOut}
        title={t('auth.signOutTitle')}
        description={pending > 0 ? t('auth.signOutPending', { count: pending }) : t('auth.signOutDescription')}
        confirmLabel={t('auth.signOut')}
        destructive={pending > 0}
        onConfirm={doSignOut}
      />
      <ConfirmDialog open={confirmDelete} onOpenChange={setConfirmDelete} title={t('settings.deleteTitle')} description={t('settings.deleteDescription')} confirmLabel={t('settings.deleteConfirm')} destructive onConfirm={doDelete} />
    </>
  )
}

function NavRow({ to, icon, label }: { to: string; icon: React.ReactNode; label: string }) {
  return (
    <Link to={to} className="flex min-h-14 items-center gap-3 px-4 text-sm hover:bg-muted/50 [&>svg:first-child]:size-5 [&>svg:first-child]:text-muted-foreground">
      {icon}
      <span className="flex-1">{label}</span>
      <ChevronRight className="size-4 text-muted-foreground" />
    </Link>
  )
}
