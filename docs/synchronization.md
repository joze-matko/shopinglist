# Synchronization

## Local-first model (client)

- One IndexedDB database per account (`sl-guest`, `sl-u-{userId}`): switching accounts never mixes
  data; signing out deletes the account's local database.
- Every mutation (`data/repository.ts`) runs `applyOpLocally` **and** appends a `PendingOperation`
  to the `ops` table in the same Dexie transaction — the UI updates instantly, offline or not.
- Guest mode keeps data locally only (no operations queued). On first sign-in the user can import
  guest lists (re-created as operations).

## Operation types

`list.create` · `list.update` · `list.delete` · `list.pref` (per-user favourite) · `item.create` ·
`item.update` (changed fields only) · `item.delete` · `list.complete` (finish shopping: trip,
product history, remove or reset purchased items).

Each operation: `opId` (unique), `listId`, `type`, `entityId`, `clientTime`, `payload`.

## Protocol

`POST /api/sync`

```jsonc
{ "deviceId": "…", "operations": [ …≤ 100 ], "lists": [{ "listId": "…", "sinceVersion": 41 }], "discover": true }
```

Response: per-operation results and per-list changes.

| Operation status | Meaning | Client action |
|---|---|---|
| `applied` / `duplicate` | Done (now or earlier) | Remove from queue |
| `rejected` (code) | Invalid / limit / conflict | Keep as "not saved" notice; list resynced fully |
| `forbidden` | Role insufficient | Same as rejected |
| `not_found` | List/item gone or no access | Drop; list resynced |
| `expired` | Older than the idempotency window (30 days) | Drop; list resynced |

| List status | Meaning |
|---|---|
| `unchanged` | `sinceVersion` is current (metadata only) |
| `delta` | Items changed since `sinceVersion` (tombstones included) + all members |
| `full` | Complete snapshot (first sync, after a rejection, or `sinceVersion` older than the purge watermark) |
| `gone` | Deleted or access revoked — client removes it (kept only if a local `list.create` is still pending) |

After applying the response the client **rebases**: still-pending operations are re-applied on top
of the server state, so local unsent changes never disappear from the UI.

`GET /api/lists/{id}/changes?since=v` with `If-None-Match: W/"v{n}"` is a cheaper single-list poll
(304 when unchanged).

## When the client syncs (adaptive, low cost)

| Trigger | Behaviour |
|---|---|
| Local change | Debounced 1.5 s, then push + pull |
| App start, back online, tab visible | Immediate sync with discovery |
| Active list open & visible | Poll every 20 s (configurable via `activeListPollSeconds`) |
| Dashboard visible | Poll every 90 s (`dashboardPollSeconds`) |
| Hidden tab / app in background | **No polling** |
| Web Push received | Service worker wakes open clients → immediate sync |
| Errors | Exponential backoff with full jitter, max 5 min; 401 → silent token refresh |

Operations failing non-transiently 4 times are quarantined (shown, not retried endlessly).

## Retention interplay

Tombstones are kept for `changeRetentionDays` (30). Purging raises `META.PurgedThroughVersion`
**before** deleting rows; a client with an older `sinceVersion` receives `full`, so a deletion can
never be missed. OP records are kept for `idempotencyRetentionDays` (30); older client operations are
answered with `expired` instead of risking a double apply.
