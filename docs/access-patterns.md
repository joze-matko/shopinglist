# Access patterns

Every hot path is a point read or a single-partition query. Request counts are storage
transactions (≈ €0.0003 per 10 000).

| # | Use case | Query | Requests |
|---|---|---|---|
| 1 | Authenticate request | `Users(userId, PROFILE)` — cached 60 s per instance | 0–1 |
| 2 | Sign in | `UserIdentities(provider:hash, ID)` → `Users(userId, PROFILE)` | 2 |
| 3 | Refresh session | `Sessions(userId, sessionId)` + conditional update | 2 |
| 4 | Authorize list access | `ShoppingLists PK=listId and (RK='META' or RK='MEMBER:{user}')`; household list: + `Households PK=householdId` (cached per request) | 1–2 |
| 5 | Poll one list (unchanged) | #4 only → `unchanged` / HTTP 304 | 1–2 |
| 6 | Poll one list (changed) | #4 + delta range query on the list partition | 2–3 |
| 7 | Discover my lists | `UserLists PK=userId` + `UserHouseholds PK=userId` + `Households PK=h` per household, then #4 per list | 2 + h + n |
| 8 | Apply a batch of ops to a list | `ShoppingLists PK=listId and RK lt 'OP:'` + OP lookup (≤ 12 keys/query) + 1 EGT | 3+ |
| 9 | Create list | OP lookup + count `UserLists PK=userId` + EGT(META, MEMBER, OP) + index upsert | 4–5 |
| 10 | Members of a list | partition load (#8 read) | 1–2 |
| 11 | Product history | `ProductHistory PK=U:{user}` + `PK=H:{h}` per household (ETag → 304) | 1 + h |
| 12 | Trips of a list | `ShoppingHistory PK={listId}:{year}` (paged, newest first) | 1+ |
| 13 | Pending invitations for me | `Invitations PK=R:{emailHash}` | 1 |
| 14 | Active invitations of a list | `Invitations PK=T:{listId}` | 1 |
| 15 | Accept invitation | point read + conditional update (claim) + membership EGT + final update | 4–6 |
| 16 | Notification processing | list partition load, conditional delete of NOTIFY, per recipient: preferences partition, user, subscriptions | 3 + 3r |
| 17 | Daily maintenance | `Maintenance PK le today` (only due days) + per task work | 1 + tasks |
| 19 | Passkey sign-in | challenge insert; then challenge point read + conditional delete, `Users(userHandle, PASSKEY:{hash})`, `Users(userId, PROFILE)`, counter update, session insert | 6 |
| 20 | My passkeys | `Users PK=userId and RK in [PASSKEY:, PASSKEY;)` | 1 |
| 18 | Registration checks | `Configuration PK=SYSTEM` (cached) + `AllowedUsers(ALLOWLIST, emailHash)` | 1–2 |

**Admin-only scans** (bounded, rare): user list (paged) and stats over `Users`.

## Authoritative vs. index — authorization never trusts an index

```
Discovery:  UserLists(userId) ─┐               (may be stale)
            UserHouseholds ────┼─► candidate list ids
                               ▼
Decision:   ShoppingLists(listId, META + MEMBER:{userId})      (authoritative)
            Households(householdId, MEMBER:{userId})            (authoritative, household lists)
```

- Knowing a list id grants nothing: without an authoritative membership row the list is reported as
  `gone` (only to clients that already knew it) and writes return `not_found` (existence not revealed).
- Stale index rows are deleted when detected (`gone` during sync, missing household during listing);
  missing rows for direct memberships are re-created on discovery.

## Cross-partition writes

Order: **authoritative first, indexes second.** If the second step fails, the system stays correct and
the index is repaired later.

| Flow | Step 1 (authoritative) | Step 2 (index / secondary) | Recovery if step 2 fails |
|---|---|---|---|
| Create list | EGT: META + owner MEMBER + OP | `UserLists` upsert, household `LIST:` row | Client retries the op → duplicate → index upsert runs again; discovery also repairs |
| Accept invitation | invitation claim (`Accepting`, ETag) → membership EGT | invitation `Accepted`, index rows | Same user may retry: `Accepting` + same user resumes |
| Remove member | MEMBER delete (EGT with META) | `UserLists` delete | Next sync: `gone` → index row deleted |
| Delete list | META.IsDeleted (EGT) | index removal, purge scheduled | Members get `gone`; purge runs from Maintenance |
| Register user | `Users` add → identity mapping insert (unique) | email index | Losing a race deletes its orphan profile; email index is rewritten on sign-in |
| Complete trip | trip row (deterministic key) + product history (idempotent per trip) | item changes in ≤ 90-item EGTs, OP record with the last | Client retry resumes; already counted products are skipped via `LastTripId` |
