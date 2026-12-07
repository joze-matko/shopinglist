# Architecture

## Overview

```
 Browser / installed PWA                         Azure (West Europe, pay-per-use only)
┌──────────────────────────────┐               ┌───────────────────────────────────────────┐
│ React 19 + TypeScript (Vite) │  HTTPS/JSON   │ Function App — Flex Consumption (FC1)     │
│  ├ IndexedDB (Dexie)  ◄──────┼──────────────►│  .NET 10 isolated worker, 512 MB, ≤ N inst│
│  │   per-account database    │  /api/*       │  ├ HTTP API (auth, sync, sharing, admin)  │
│  ├ pending-operation queue   │               │  ├ Queue trigger: notifications           │
│  ├ SyncEngine (adaptive poll)│               │  └ Timers: maintenance (daily), backup    │
│  └ Service worker (Workbox)  │◄── Web Push ──┤                    │ managed identity      │
│      precache + push         │  (FCM/Mozilla │                    ▼                       │
└──────────────────────────────┘   /Apple/WNS) │ Storage account (Standard_LRS)             │
  hosted on Static Web Apps (Free)             │  ├ Table Storage — all application data    │
                                               │  ├ Queue "notifications"                   │
                                               │  └ Blob: deployment package, backups       │
                                               └───────────────────────────────────────────┘
```

Nothing runs continuously: the Function App scales to zero, Table Storage and queues bill per
transaction, Static Web Apps Free has no charge.

## Key decisions

| Decision | Why | Trade-off |
|---|---|---|
| **Local-first client** — every change is applied to IndexedDB first and queued as an idempotent operation | Instant UI, full offline use, guest mode without an account | Sync protocol and conflict rules needed (see [synchronization](synchronization.md)) |
| **Azure Table Storage as the only database** | Cheapest durable store (≈ €0.0003 / 10k transactions), no server | No joins, no secondary indexes, 100-entity transactions within one partition → data model designed from access patterns ([storage model](storage-model.md)) |
| **One partition per shopping list** (META + items + members + outbox + idempotency records) | Every list mutation is one atomic entity group transaction; META's ETag serializes writers | A list is bounded (≤ 300 items, ≤ 20 members) — fine for shopping lists |
| **Authoritative membership in the list/household partition; per-user indexes only for discovery** | Authorization can never rely on a stale index | Index repair logic ([access patterns](access-patterns.md)) |
| **Flex Consumption** (not Linux Consumption) | .NET 10 isolated is supported on Flex; Linux Consumption is being retired and does not run .NET 10 | Cold starts (≈ 1–3 s) after idle periods |
| **Standalone Function App + CORS** instead of SWA-linked API | Linking an existing Function App ("bring your own functions") requires SWA Standard (≈ €9/month) | Cross-site refresh cookie (`SameSite=None`) unless a shared custom domain is used ([authentication](authentication.md)) |
| **Own short-lived JWT + rotating refresh cookie after server-side Google ID-token validation** | No paid identity provider; Google proves identity once per session | We own session security (tested) |
| **Adaptive polling + Web Push**, no SignalR/WebSockets | Zero idle cost; push wakes clients for timely updates | Updates in seconds, not milliseconds |
| **Notification outbox row written in the same transaction as the change** | No lost or duplicated summaries, natural aggregation | At-most-once delivery (documented) |

## Backend structure (`src/backend/ShoppingList.Api`)

| Folder | Content |
|---|---|
| `Functions/` | HTTP endpoints (thin), queue and timer triggers, shared `Api` helper (auth, CSRF, rate limit, errors) |
| `Application/` | Use cases: `SyncService`, `SharingService`, `HouseholdService`, `AccountService`, `AdminService`, `HistoryService`, `MaintenanceService`, `BackupService`, `ListAccessService` (authorization), `ListWriter` (optimistic-concurrency helper) |
| `Auth/` | Google token validation, access tokens, refresh sessions, sign-in/registration, dev-auth guard |
| `Storage/` | Focused repositories per aggregate, entities, key conventions (`Keys`) — Azure SDK types stay here |
| `Notifications/` | Queue abstraction, Web Push / mock sender, notification texts |
| `Contracts/` | Wire DTOs (mirrored in `src/frontend/src/sync/contracts.ts`) |

No generic repository, no MediatR/CQRS: services call repositories directly. Services are stateless
singletons over thread-safe SDK clients.

## Frontend structure (`src/frontend/src`)

| Folder | Content |
|---|---|
| `data/` | Dexie database (one per account), operation types, `applyOpLocally`, repository (mutations = local apply + enqueue in one transaction) |
| `sync/` | `SyncEngine` (batching, backoff, rebase), API client, endpoint wrappers, contracts |
| `auth/` | Session store (access token in memory only), Google Identity Services loader |
| `features/` | Screens: dashboard, list, shopping mode, products, history, sharing, households, invitations, settings, admin, PWA install/update |
| `platform/` | Capacitor-ready abstractions (share, notifications, storage, device, deep links, barcode, camera, identity) with web implementations |
| `monetization/` | Disabled entitlement/advertising/feature-flag abstractions |
| `i18n/` | i18next; `sl` and `en` complete, `de`/`hr`/`it` prepared |

## Assumptions

- Lists are small (≤ 300 items, ≤ 20 direct members); a household has ≤ 20 members.
- Typical use is a family or flatmates; simultaneous edits to the same list are rare but must be safe.
- Euro pricing, West Europe region; one environment ("prod") plus local development.
- Users have a Google account. Other providers can be added behind `IExternalIdentityValidator`.
- Legal texts (privacy policy, terms) are placeholders that the operator must complete.
