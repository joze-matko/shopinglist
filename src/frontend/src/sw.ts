/// <reference lib="webworker" />
import { cleanupOutdatedCaches, createHandlerBoundToURL, precacheAndRoute } from 'workbox-precaching'
import { NavigationRoute, registerRoute } from 'workbox-routing'

declare const self: ServiceWorkerGlobalScope

// Application shell: precached at install time so the app starts fully offline.
precacheAndRoute(self.__WB_MANIFEST)
cleanupOutdatedCaches()

// SPA navigation fallback (deep links like /lists/:id work offline). API traffic is never cached
// here: private data lives only in the account-isolated IndexedDB.
registerRoute(new NavigationRoute(createHandlerBoundToURL('/index.html'), { denylist: [/^\/api\//] }))

self.addEventListener('message', (event) => {
  if ((event.data as { type?: string } | undefined)?.type === 'SKIP_WAITING') void self.skipWaiting()
})

interface PushPayload {
  title?: string
  body?: string
  url?: string
  tag?: string
  listId?: string
  type?: string
}

self.addEventListener('push', (event) => {
  let data: PushPayload = {}
  try {
    data = (event.data?.json() as PushPayload) ?? {}
  } catch {
    data = { title: event.data?.text() }
  }
  event.waitUntil(
    (async () => {
      // Tell open windows to synchronize (push-triggered sync instead of frequent polling).
      const clients = await self.clients.matchAll({ type: 'window', includeUncontrolled: true })
      clients.forEach((c) => c.postMessage({ type: 'sync', listId: data.listId }))
      // Browsers require a visible notification for every push (userVisibleOnly).
      await self.registration.showNotification(data.title ?? 'Shopping list', {
        body: data.body ?? '',
        tag: data.tag ?? data.listId ?? 'general',
        icon: '/pwa-192x192.png',
        badge: '/badge-72x72.png',
        data: { url: data.url ?? '/' },
      })
    })(),
  )
})

self.addEventListener('notificationclick', (event) => {
  event.notification.close()
  const url = new URL((event.notification.data as { url?: string } | undefined)?.url ?? '/', self.location.origin)
  if (url.origin !== self.location.origin) return
  event.waitUntil(
    (async () => {
      const clients = await self.clients.matchAll({ type: 'window', includeUncontrolled: true })
      for (const c of clients) {
        if ('focus' in c) {
          await c.focus()
          await (c as WindowClient).navigate(url.href).catch(() => undefined)
          return
        }
      }
      await self.clients.openWindow(url.href)
    })(),
  )
})
