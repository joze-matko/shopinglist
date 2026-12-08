import { useEffect, useState } from 'react'
import { useNavigate } from 'react-router'
import { useTranslation } from 'react-i18next'
import { KeyRound, LoaderCircle } from 'lucide-react'
import { toast } from 'sonner'
import { browserSupportsWebAuthn } from '@simplewebauthn/browser'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { AuthError, checkPasskeySetup, signUpWithPasskey } from '@/auth/session'
import { refreshHouseholds } from '@/features/households/householdSync'
import { loadServerPreferences } from '@/features/settings/preferencesSync'
import { GuestImportDialog } from './GuestImportDialog'

/**
 * Opened from an administrator's one-time link (/passkey-setup#<token>): creates the account with a passkey,
 * for people without a Google account. The token travels in the URL fragment, so it never reaches server logs.
 */
export function PasskeySetupPage() {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const [token] = useState(() => decodeURIComponent(window.location.hash.slice(1)))
  const [email, setEmail] = useState<string | null>(null)
  const [name, setName] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [importOpen, setImportOpen] = useState(false)
  const supported = browserSupportsWebAuthn()

  useEffect(() => {
    if (!token) {
      setError('setup_link_invalid')
      return
    }
    checkPasskeySetup(token)
      .then((r) => setEmail(r.email))
      .catch((e: unknown) => setError(e instanceof AuthError ? e.code : 'network_error'))
  }, [token])

  const create = async () => {
    setBusy(true)
    setError(null)
    try {
      await signUpWithPasskey(token, name.trim())
      history.replaceState(null, '', window.location.pathname) // the link is used up; drop it from the address bar
      void refreshHouseholds().catch(() => undefined)
      void loadServerPreferences()
      setImportOpen(true)
    } catch (e) {
      const code = e instanceof AuthError ? e.code : 'network_error'
      if (code !== 'passkey_cancelled') setError(code)
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="flex min-h-dvh flex-col items-center justify-center gap-8 px-6 py-12">
      <div className="flex flex-col items-center gap-3 text-center">
        <div className="relative">
          <div className="bg-brand absolute inset-0 rounded-[2rem] opacity-50 blur-2xl" aria-hidden="true" />
          <div className="bg-brand relative flex size-24 items-center justify-center rounded-[2rem] text-white shadow-glow">
            <KeyRound className="size-12" strokeWidth={2.2} />
          </div>
        </div>
        <h1 className="text-[28px] leading-9 font-extrabold tracking-[-0.02em]">{t('passkeys.setupTitle')}</h1>
        {email && <p className="max-w-xs text-muted-foreground">{t('passkeys.setupDescription', { email })}</p>}
        {!email && !error && (
          <p className="flex items-center gap-2 text-muted-foreground"><LoaderCircle className="size-4 animate-spin" /> {t('passkeys.setupChecking')}</p>
        )}
      </div>

      <div className="grid w-full max-w-xs gap-4">
        {email && supported && (
          <form className="grid gap-4" onSubmit={(e) => { e.preventDefault(); void create() }}>
            <div className="grid gap-1.5">
              <Label htmlFor="setup-name">{t('passkeys.setupName')}</Label>
              <Input id="setup-name" value={name} onChange={(e) => setName(e.target.value)} maxLength={60} autoComplete="name" className="h-12 rounded-full bg-card px-5 shadow-card" />
            </div>
            <Button type="submit" size="lg" className="h-12 rounded-full text-base font-semibold" disabled={busy} data-testid="passkey-create">
              {busy ? <LoaderCircle className="animate-spin" /> : <KeyRound />} {t('passkeys.setupCreate')}
            </Button>
          </form>
        )}
        {email && !supported && <p className="rounded-[20px] bg-card p-4 text-center text-sm text-muted-foreground shadow-card">{t('passkeys.unsupported')}</p>}
        {error && (
          <p role="alert" className="rounded-[20px] bg-destructive/10 p-4 text-center text-sm text-destructive">
            {t(`auth.errors.${error}`, t('auth.errors.generic'))}
          </p>
        )}
        {error === 'account_exists' && <Button variant="ghost" onClick={() => navigate('/signin')}>{t('auth.signIn')}</Button>}
      </div>
      <GuestImportDialog
        open={importOpen}
        onDone={() => {
          setImportOpen(false)
          toast.success(t('auth.welcome'))
          navigate('/', { replace: true })
        }}
      />
    </div>
  )
}
