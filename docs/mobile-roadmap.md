# Mobile roadmap (Android / iOS)

Goal: ship native apps with **Capacitor** wrapping the same React code, without rewriting business
logic.

## Already prepared

| Concern | Web implementation today | Native replacement | Location |
|---|---|---|---|
| Share | Web Share API / clipboard | `@capacitor/share` | `platform/` |
| Notifications | Web Push (VAPID) | FCM / APNs via `@capacitor/push-notifications` (server: add a native sender beside `WebPushSender`) | `platform/`, `Notifications/IPushSender` |
| Storage | IndexedDB (Dexie) | unchanged (works in WebView) | `data/` |
| Device info | `navigator` | `@capacitor/device` | `platform/` |
| Deep links | `/invite#token` URLs | App Links / Universal Links to the same paths | `platform/`, router |
| Barcode / camera | not implemented (interface only) | ML Kit / camera plugins | `platform/` |
| Identity | Google Identity Services (web) | Native Google/Apple sign-in → ID token → same `/api/auth/google` endpoint | `auth/`, `IExternalIdentityValidator` |

Business logic (operations, local apply, sync engine, conflict handling) is platform-independent
TypeScript; the server API is the same for all clients.

## Steps

1. Add Capacitor (`@capacitor/core`, `android`, `ios`), set `webDir` to `dist`.
2. Native platform implementations in `platform/native.ts`, selected at startup.
3. Auth for native: refresh token in secure storage (Keychain/Keystore) sent in a header to a
   native-only refresh endpoint (cookies are unreliable in WebViews); keep the web cookie flow.
4. Native push: device tokens in `PushSubscriptions` with `Platform=android|ios`; FCM HTTP v1 sender
   (free) and APNs (Apple developer account required — paid, needs approval).
5. Sign in with Apple (App Store requirement when offering Google sign-in) → `AppleIdentityValidator`.
6. Store listings, privacy labels (data collected: email, name; no tracking).
