# Concurrency

## Per-list serialization with the META ETag

Every write to a list partition is one entity group transaction that **always** contains
`UpdateReplace(META, etag)`. If another writer committed first, the whole transaction fails with
412 and nothing is written. The writer reloads the partition and re-applies its operations to the
fresh state (`SyncService.ApplyChunkAsync`, `ListWriter.ExecuteAsync`).

- Retries: up to 10 attempts, exponential backoff with jitter, capped at 2 s.
- If still contended: HTTP `503 busy`. Sync requests are idempotent, so the client simply retries.
- Version: META.Version increases by one per committed transaction; changed items get that version.
  Clients sync deltas with `Version gt sinceVersion`.

Tested: 20 parallel requests from 5 users on one list → all 40 items present, 20 distinct versions,
no lost updates (`SyncTests.Concurrent_writers_on_one_list_are_serialized_without_lost_updates`).

## Conflict rules

| Situation | Outcome |
|---|---|
| Two users edit **different fields** of an item | Both kept (operations carry only changed fields; merged in server order) |
| Two users edit the **same field** | Last committed operation wins (server order) |
| Item deleted, then updated by someone offline | Delete wins; the update returns `not_found` and the client receives a full snapshot |
| Item added twice with the same id (retry) | Applied once (`OP:` record / existing item → `duplicate`) |
| Purchased toggled by two users | Last committed wins; `PurchasedBy/At` follow the winning toggle |
| List deleted while others edit | Writes return `not_found`; members receive `gone` |
| Member removed while offline | Their queued writes return `not_found`; list becomes `gone` locally |
| Limit reached (items, members) | Operation `rejected` with a code; list re-sent as full snapshot |
| Trip completion races with item edits | Each completion batch re-reads current state; only items still purchased are removed/reset |

The client never silently drops a rejected change: rejected operations are shown in the list
("could not be saved") until dismissed (`RejectedOpsNotice`).

## Other optimistic-concurrency points

| Entity | Mechanism |
|---|---|
| Invitation acceptance | Conditional update `Pending → Accepting` (single use under concurrency — tested with 6 parallel accepts) |
| First sign-in race | Identity mapping is insert-only; the losing request deletes its orphan profile and uses the winner |
| User counter (`MaxUsers`) | ETag-protected counter in `Configuration` |
| Refresh-token rotation | Conditional session update; concurrent refresh from parallel tabs is tolerated (60 s grace) |
| Product history | EGT with per-entity ETags; retried on conflict |
| Notification outbox claim | `Delete(NOTIFY, etag)`; on 412 re-read and retry |
| Daily notification counter | Conditional update with ETag |
| Admin edits of users / household rename | Conditional update; 409 to the caller on conflict |
