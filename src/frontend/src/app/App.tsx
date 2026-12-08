import { lazy, Suspense } from 'react'
import { BrowserRouter, Navigate, Route, Routes } from 'react-router'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { TooltipProvider } from '@/components/ui/tooltip'
import { Toaster } from '@/components/ui/sonner'
import { AppShell } from './AppShell'
import { DashboardPage } from '@/features/dashboard/DashboardPage'
import { ListPage } from '@/features/lists/ListPage'
import { ShoppingModePage } from '@/features/shopping/ShoppingModePage'

// Less frequently used screens are split into separate chunks (still precached for offline use).
const ProductHistoryPage = lazy(() => import('@/features/products/ProductHistoryPage').then((m) => ({ default: m.ProductHistoryPage })))
const ShoppingHistoryPage = lazy(() => import('@/features/history/ShoppingHistoryPage').then((m) => ({ default: m.ShoppingHistoryPage })))
const SettingsPage = lazy(() => import('@/features/settings/SettingsPage').then((m) => ({ default: m.SettingsPage })))
const NotificationSettingsPage = lazy(() => import('@/features/settings/NotificationSettingsPage').then((m) => ({ default: m.NotificationSettingsPage })))
const CategoriesPage = lazy(() => import('@/features/settings/CategoriesPage').then((m) => ({ default: m.CategoriesPage })))
const HouseholdsPage = lazy(() => import('@/features/households/HouseholdsPage').then((m) => ({ default: m.HouseholdsPage })))
const InvitationPage = lazy(() => import('@/features/invitations/InvitationPage').then((m) => ({ default: m.InvitationPage })))
const SignInPage = lazy(() => import('@/features/auth/SignInPage').then((m) => ({ default: m.SignInPage })))
const AdminPage = lazy(() => import('@/features/admin/AdminPage').then((m) => ({ default: m.AdminPage })))
const InstallPage = lazy(() => import('@/features/pwa/InstallPage').then((m) => ({ default: m.InstallPage })))
const PasskeySetupPage = lazy(() => import('@/features/auth/PasskeySetupPage').then((m) => ({ default: m.PasskeySetupPage })))
const PasskeysPage = lazy(() => import('@/features/settings/PasskeysPage').then((m) => ({ default: m.PasskeysPage })))
const LegalPage = lazy(() => import('@/features/legal/LegalPage').then((m) => ({ default: m.LegalPage })))

const queryClient = new QueryClient({
  defaultOptions: {
    // Server-only data (members, households, admin). Shopping data lives in IndexedDB instead.
    queries: { staleTime: 60_000, retry: 1, refetchOnWindowFocus: false, networkMode: 'online' },
  },
})

export function App() {
  return (
    <QueryClientProvider client={queryClient}>
      <TooltipProvider delayDuration={400}>
        <BrowserRouter>
          <Suspense fallback={null}>
            <Routes>
              <Route path="/signin" element={<SignInPage />} />
              <Route path="/passkey-setup" element={<PasskeySetupPage />} />
              <Route element={<AppShell />}>
                <Route index element={<DashboardPage />} />
                <Route path="lists/:listId" element={<ListPage />} />
                <Route path="lists/:listId/shop" element={<ShoppingModePage />} />
                <Route path="products" element={<ProductHistoryPage />} />
                <Route path="history" element={<ShoppingHistoryPage />} />
                <Route path="settings" element={<SettingsPage />} />
                <Route path="settings/notifications" element={<NotificationSettingsPage />} />
                <Route path="settings/categories" element={<CategoriesPage />} />
                <Route path="settings/households" element={<HouseholdsPage />} />
                <Route path="settings/install" element={<InstallPage />} />
                <Route path="settings/passkeys" element={<PasskeysPage />} />
                <Route path="invite" element={<InvitationPage />} />
                <Route path="admin" element={<AdminPage />} />
                <Route path="privacy" element={<LegalPage kind="privacy" />} />
                <Route path="terms" element={<LegalPage kind="terms" />} />
                <Route path="*" element={<Navigate to="/" replace />} />
              </Route>
            </Routes>
          </Suspense>
        </BrowserRouter>
        <Toaster position="top-center" offset={{ top: 'calc(env(safe-area-inset-top) + 12px)' }} />
      </TooltipProvider>
    </QueryClientProvider>
  )
}
