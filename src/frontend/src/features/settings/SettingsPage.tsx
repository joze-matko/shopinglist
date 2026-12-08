import { useState } from 'react'
import { Link, useNavigate } from 'react-router'
import { useTranslation } from 'react-i18next'
import { Bell, ChevronRight, Download, FileText, Home, KeyRound, Languages, LogOut, Moon, Shield, Smartphone, Tags, Trash2, UserRound } from 'lucide-react'
import { toast } from 'sonner'
import { PageHeader } from '@/components/common/PageHeader'
import { SyncIndicator } from '@/components/common/SyncIndicator'
import { ConfirmDialog } from '@/components/common/ConfirmDialog'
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
      <div className="mx-auto grid max-w-2xl gap-7 px-4 pt-2 pb-4">
        <section>
          <div className="ios-group [--ios-inset:61px]">
            {account ? (
              <div className="flex items-center gap-3 px-4 py-3">
                <span className="bg-brand flex size-[64px] shrink-0 items-center justify-center rounded-full text-[26px] font-bold text-white shadow-glow">{account.displayName.slice(0, 1).toUpperCase()}</span>
                <div className="min-w-0 flex-1">
                  <div className="truncate text-[20px] leading-6 font-semibold">{account.displayName}</div>
                  <div className="truncate text-[13px] text-muted-foreground">{account.email}</div>
                  <div className="text-[13px] text-muted-foreground">{t(`sync.state.${sync.state}`)}{pending > 0 && ` · ${t('sync.pending', { count: pending })}`}</div>
                </div>
              </div>
            ) : (
              <Link to="/signin" className="flex items-center gap-3 px-4 py-3 active:bg-muted/60">
                <span className="bg-brand flex size-[64px] shrink-0 items-center justify-center rounded-full text-white shadow-glow"><UserRound className="size-8" /></span>
                <div className="min-w-0 flex-1">
                  <div className="text-[20px] leading-6 font-semibold">{t('settings.guestTitle')}</div>
                  <div className="text-[13px] text-muted-foreground">{t('settings.guestDescription')}</div>
                </div>
                <ChevronRight className="size-4 shrink-0 text-muted-foreground/50" strokeWidth={2.5} />
              </Link>
            )}
            {account && <NavRow to="/settings/households" tile="bg-gradient-to-br from-amber-400 to-orange-500" icon={<Home />} label={t('households.title')} />}
            {account && <NavRow to="/settings/passkeys" tile="bg-brand" icon={<KeyRound />} label={t('passkeys.title')} />}
            {account && <NavRow to="/settings/notifications" tile="bg-gradient-to-br from-rose-400 to-red-500" icon={<Bell />} label={t('notifications.title')} />}
            {account?.isAdmin && <NavRow to="/admin" tile="bg-gradient-to-br from-slate-500 to-slate-700" icon={<Shield />} label={t('admin.title')} />}
          </div>
        </section>

        <section>
          <h2 className="ios-section-header">{t('settings.preferences')}</h2>
          <div className="ios-group [--ios-inset:61px]">
            <Row tile="bg-gradient-to-br from-sky-400 to-blue-600" icon={<Languages />} label={t('settings.language')}>
              <Select value={i18n.resolvedLanguage} onValueChange={(v) => void saveLanguage(v)}>
                <SelectTrigger className="h-auto w-auto gap-1 border-0 bg-transparent p-0 text-[17px] text-muted-foreground shadow-none focus-visible:ring-0 dark:bg-transparent"><SelectValue /></SelectTrigger>
                <SelectContent align="end">{LANGUAGES.map((l) => <SelectItem key={l.code} value={l.code}>{l.label}{!l.complete && ' (beta)'}</SelectItem>)}</SelectContent>
              </Select>
            </Row>
            <Row tile="bg-gradient-to-br from-indigo-400 to-violet-600" icon={<Moon />} label={t('settings.theme')}>
              <Select value={theme} onValueChange={(v) => setTheme(v as Theme)}>
                <SelectTrigger className="h-auto w-auto gap-1 border-0 bg-transparent p-0 text-[17px] text-muted-foreground shadow-none focus-visible:ring-0 dark:bg-transparent"><SelectValue /></SelectTrigger>
                <SelectContent align="end">
                  <SelectItem value="system">{t('settings.themes.system')}</SelectItem>
                  <SelectItem value="light">{t('settings.themes.light')}</SelectItem>
                  <SelectItem value="dark">{t('settings.themes.dark')}</SelectItem>
                </SelectContent>
              </Select>
            </Row>
            <NavRow to="/settings/categories" tile="bg-gradient-to-br from-emerald-400 to-green-600" icon={<Tags />} label={t('categories.title')} />
            <NavRow to="/settings/install" tile="bg-gradient-to-br from-fuchsia-400 to-pink-600" icon={<Smartphone />} label={t('install.title')} />
          </div>
        </section>

        <section>
          <h2 className="ios-section-header">{t('settings.about')}</h2>
          <div className="ios-group [--ios-inset:61px]">
            <NavRow to="/privacy" tile="bg-gradient-to-br from-teal-400 to-cyan-600" icon={<Shield />} label={t('legal.privacy')} />
            <NavRow to="/terms" tile="bg-gradient-to-br from-slate-400 to-slate-600" icon={<FileText />} label={t('legal.terms')} />
          </div>
          <p className="px-4 pt-1.5 text-[13px] text-muted-foreground">{t('settings.version', { version: __APP_VERSION__ })}</p>
        </section>

        {account && (
          <section className="grid gap-7">
            <div className="ios-group">
              <ActionRow onClick={doExport}><Download className="size-5" /> {t('settings.export')}</ActionRow>
              <ActionRow onClick={() => setConfirmSignOut(true)}><LogOut className="size-5" /> {t('auth.signOut')}</ActionRow>
            </div>
            <div className="ios-group">
              <ActionRow destructive onClick={() => setConfirmDelete(true)}><Trash2 className="size-5" /> {t('settings.deleteAccount')}</ActionRow>
            </div>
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

/** iOS Settings-style coloured symbol tile. */
function Tile({ className, children }: { className: string; children: React.ReactNode }) {
  return <span className={`flex size-[32px] shrink-0 items-center justify-center rounded-[10px] text-white shadow-sm [&_svg]:size-[18px] ${className}`}>{children}</span>
}

function Row({ tile, icon, label, children }: { tile: string; icon: React.ReactNode; label: string; children: React.ReactNode }) {
  return (
    <div className="flex min-h-[52px] items-center gap-[13px] pr-4 pl-4">
      <Tile className={tile}>{icon}</Tile>
      <span className="flex-1 text-[17px]">{label}</span>
      {children}
    </div>
  )
}

function NavRow({ to, tile, icon, label }: { to: string; tile: string; icon: React.ReactNode; label: string }) {
  return (
    <Link to={to} className="flex min-h-[52px] items-center gap-[13px] pr-4 pl-4 active:bg-muted/60">
      <Tile className={tile}>{icon}</Tile>
      <span className="flex-1 text-[17px]">{label}</span>
      <ChevronRight className="size-4 text-muted-foreground/50" strokeWidth={2.5} />
    </Link>
  )
}

function ActionRow({ onClick, destructive = false, children }: { onClick: () => void; destructive?: boolean; children: React.ReactNode }) {
  return (
    <button type="button" onClick={onClick} className={`flex min-h-[52px] w-full items-center gap-3 px-4 text-left text-[17px] active:bg-muted/60 ${destructive ? 'text-destructive' : 'text-primary'}`}>
      {children}
    </button>
  )
}
