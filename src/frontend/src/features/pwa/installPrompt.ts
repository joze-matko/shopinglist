import { createStore } from '@/lib/store'

interface BeforeInstallPromptEvent extends Event {
  prompt(): Promise<void>
  userChoice: Promise<{ outcome: 'accepted' | 'dismissed' }>
}

/** Captures the Chromium install prompt so it can be offered at a meaningful moment. */
export const installPromptStore = createStore<BeforeInstallPromptEvent | null>(null)

export function initInstallPrompt(): void {
  window.addEventListener('beforeinstallprompt', (e) => {
    e.preventDefault()
    installPromptStore.set(e as BeforeInstallPromptEvent)
  })
  window.addEventListener('appinstalled', () => installPromptStore.set(null))
}

export async function promptInstall(): Promise<boolean> {
  const e = installPromptStore.get()
  if (!e) return false
  await e.prompt()
  const choice = await e.userChoice
  installPromptStore.set(null)
  return choice.outcome === 'accepted'
}
