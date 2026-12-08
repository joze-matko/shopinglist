import { useEffect, useRef, useState } from 'react'
import { useNavigate, useSearchParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import { KeyRound, ShoppingBasket, WifiOff } from 'lucide-react'
import { browserSupportsWebAuthn } from '@simplewebauthn/browser'
import { toast } from 'sonner'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { config } from '@/config'
import { AuthError, signInDev, signInWithGoogleCredential, signInWithPasskey } from '@/auth/session'
import { renderGoogleButton } from '@/auth/google'
import { INVITE_TOKEN_KEY } from '@/features/invitations/InvitationPage'
import { GuestImportDialog } from './GuestImportDialog'
import { refreshHouseholds } from '@/features/households/householdSync'
import { loadServerPreferences } from '@/features/settings/preferencesSync'

export function SignInPage() {
  const { t, i18n } = useTranslation()
  const navigate = useNavigate()
  const [params] = useSearchParams()
  const next = params.get('next') ?? '/'
  const buttonRef = useRef<HTMLDivElement>(null)
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [importOpen, setImportOpen] = useState(false)
  const [devEmail, setDevEmail] = useState('ana@example.com')
  const [devName, setDevName] = useState('Ana')
  const passkeys = config.backendEnabled && browserSupportsWebAuthn()

  const afterSignIn = async () => {
    void refreshHouseholds().catch(() => undefined)
    void loadServerPreferences()
    setImportOpen(true)
  }

  const handle = async (fn: () => Promise<unknown>) => {
    setBusy(true)
    setError(null)
    try {
      await fn()
      await afterSignIn()
    } catch (e) {
      const code = e instanceof AuthError ? e.code : 'network_error'
      if (code !== 'passkey_cancelled') setError(code)
    } finally {
      setBusy(false)
    }
  }

  useEffect(() => {
    if (!config.googleClientId || !buttonRef.current || !navigator.onLine) return
    const invitationToken = sessionStorage.getItem(INVITE_TOKEN_KEY) ?? undefined
    renderGoogleButton(buttonRef.current, i18n.language, (idToken) => void handle(() => signInWithGoogleCredential(idToken, invitationToken))).catch(() => setError('gsi_unavailable'))
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [i18n.language])

  return (
    <div className="flex min-h-dvh flex-col items-center justify-center gap-8 px-6 py-12">
      <div className="flex flex-col items-center gap-3 text-center">
        <div className="relative">
          <div className="bg-brand absolute inset-0 rounded-[2rem] opacity-50 blur-2xl" aria-hidden="true" />
          <div className="bg-brand relative flex size-24 items-center justify-center rounded-[2rem] text-white shadow-glow">
            <ShoppingBasket className="size-12" strokeWidth={2.2} />
          </div>
        </div>
        <h1 className="text-[32px] leading-10 font-extrabold tracking-[-0.02em]">{t('app.name')}</h1>
        <p className="max-w-xs text-muted-foreground">{t('auth.tagline')}</p>
      </div>

      <div className="grid w-full max-w-xs gap-4">
        {!navigator.onLine && <p className="flex items-center gap-2 rounded-xl bg-muted p-3 text-sm"><WifiOff className="size-4" /> {t('auth.offline')}</p>}
        {config.googleClientId ? <div ref={buttonRef} className="flex min-h-11 justify-center" aria-busy={busy} /> : !config.devAuth && !passkeys && <p className="text-center text-sm text-muted-foreground">{t('auth.notConfigured')}</p>}

        {passkeys && (
          <>
            {config.googleClientId && (
              <div className="flex items-center gap-3 text-xs font-medium text-muted-foreground uppercase" aria-hidden="true">
                <span className="h-px flex-1 bg-border" /> {t('passkeys.or')} <span className="h-px flex-1 bg-border" />
              </div>
            )}
            <Button variant="outline" size="lg" className="h-11 rounded-full bg-card text-[15px] font-semibold shadow-card" disabled={busy} onClick={() => void handle(signInWithPasskey)} data-testid="passkey-signin">
              <KeyRound className="size-5" /> {t('passkeys.signIn')}
            </Button>
            <p className="text-center text-xs text-muted-foreground">{t('passkeys.noGoogle')}</p>
          </>
        )}

        {config.devAuth && (
          <form className="grid gap-3 rounded-2xl border border-dashed border-amber-400 p-4" onSubmit={(e) => { e.preventDefault(); void handle(() => signInDev(devEmail, devName)) }}>
            <p className="text-xs font-semibold text-amber-600 uppercase">{t('auth.devMode')}</p>
            <div className="grid gap-1.5"><Label htmlFor="dev-email">Email</Label><Input id="dev-email" value={devEmail} onChange={(e) => setDevEmail(e.target.value)} /></div>
            <div className="grid gap-1.5"><Label htmlFor="dev-name">{t('auth.displayName')}</Label><Input id="dev-name" value={devName} onChange={(e) => setDevName(e.target.value)} /></div>
            <Button type="submit" disabled={busy} data-testid="dev-signin">{t('auth.signIn')}</Button>
          </form>
        )}

        {error && <p role="alert" className="rounded-xl bg-destructive/10 p-3 text-center text-sm text-destructive">{t(`auth.errors.${error}`, t('auth.errors.generic'))}</p>}

        <Button variant="ghost" onClick={() => navigate('/')}>{t('auth.continueOffline')}</Button>
        <p className="text-center text-xs text-muted-foreground">
          {t('auth.legalPrefix')} <a className="underline" href="/privacy">{t('legal.privacy')}</a> · <a className="underline" href="/terms">{t('legal.terms')}</a>
        </p>
      </div>
      <GuestImportDialog
        open={importOpen}
        onDone={() => {
          setImportOpen(false)
          toast.success(t('auth.welcome'))
          navigate(next, { replace: true })
        }}
      />
    </div>
  )
}
