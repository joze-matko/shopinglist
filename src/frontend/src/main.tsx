import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import './index.css'
import './i18n'
import { App } from './app/App'
import { initTheme } from './app/theme'
import { initAuth } from './auth/session'
import { syncEngine } from './sync/engine'
import { initInstallPrompt } from './features/pwa/installPrompt'
import { loadServerPreferences } from './features/settings/preferencesSync'
import { refreshHouseholds } from './features/households/householdSync'
import { authStore } from './auth/session'

initTheme()
initInstallPrompt()
initAuth()
syncEngine.start()
// Ask the browser to keep IndexedDB data (protects offline changes from storage eviction).
void navigator.storage?.persist?.()

let loadedFor: string | null = null
authStore.subscribe(() => {
  const s = authStore.get()
  if (s.status === 'signed-in' && s.account && loadedFor !== s.account.userId) {
    loadedFor = s.account.userId
    void loadServerPreferences()
    void refreshHouseholds().catch(() => undefined)
  }
})

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <App />
  </StrictMode>,
)
