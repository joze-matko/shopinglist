# Push notifications

Standard Web Push (RFC 8030/8291) with VAPID (RFC 8292) — no Notification Hubs, no third-party
service besides the browsers' own push services. Library: `Lib.Net.Http.WebPush` (MIT).

## Flow

```
Sync EGT (items added)            ShoppingLists/{listId}/NOTIFY  ← counts per actor merged in the same transaction
        │ new outbox row?
        ▼
Queue "notifications" (visibility delay = aggregation window, default 60 s)
        ▼
ProcessNotification (queue trigger)
  1. claim: Delete(NOTIFY, ETag)  — retried on 412, gives up silently if already claimed
  2. recipients = direct + household members, excluding activity that is their own
  3. per recipient: preferences (enabled, type flags, muted list), daily cap, subscriptions
  4. send; 404/410 → subscription deleted
```

- **Aggregation**: all changes within the window become one notification per recipient
  ("Ana added 3 items to Weekend"). Several actors → "2 people …".
- **No content**: payload = list name, a count summary, URL, type, tag. Item names never leave the
  database through push.
- **Private lists** (single member, no household) never create an outbox row (no cost).
- **Lost queue message**: if an outbox row is older than 5 windows when the next change arrives, a new
  message is enqueued.
- **Delivery semantics**: at-most-once (claim before send). Failures to send are logged; queue retries
  (max 5, then poison queue) cover processing exceptions.
- **Invitations**: an invitation addressed to a registered user enqueues a push immediately.

## Preferences

Settings → Notifications: master switch, items added, list changed, shopping completed, invitations,
household; per-list mute. Daily cap per user (`notificationsPerUserPerDay`, default 50).

## Client

- Subscribe: Settings → Notifications → enable; requires permission, uses `VITE_VAPID_PUBLIC_KEY`
  (or the key from `GET /api/config/public`). One subscription per device id; at most
  `pushSubscriptionsPerUser` (oldest replaced).
- Service worker shows the notification and posts a `sync` message to open windows, which triggers an
  immediate sync. Clicking opens/focuses the list.
- **iOS/iPadOS**: Web Push works only for the PWA added to the Home Screen (iOS 16.4+).

## Configuration

| Setting | Values |
|---|---|
| `Push__Mode` | `WebPush` (production), `Mock` (local/tests — recorded in memory), `Disabled` |
| `Push__VapidPublicKey` / `Push__VapidPrivateKey` | P-256 key pair (base64url). Generate with `npm run dev:secrets` (local) or any VAPID generator; use a separate pair for production |
| `Push__VapidSubject` | `mailto:` contact |
| `Push__AggregationSeconds` | default 60 |

Bicep sets `Push__Mode=Disabled` when no VAPID public key is provided.

## Verification status

Aggregation, recipient selection, muting and the outbox claim are covered by integration tests with
the mock sender. Delivery to real browser push services has **not** been verified in this repository
(it requires a deployed HTTPS origin).
