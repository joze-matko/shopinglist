# Storage model

All tables live in one Standard_LRS storage account. `PK` = PartitionKey, `RK` = RowKey.
Entity classes: `src/backend/ShoppingList.Api/Storage/Entities.cs` and `ListPartition.cs`; key
helpers: `Storage/Keys.cs`.

## Tables

| Table | PK | RK | Authoritative? | Notes |
|---|---|---|---|---|
| **ShoppingLists** | `listId` | `META` · `ITEM:{itemId}` · `MEMBER:{userId}` · `NOTIFY` · `OP:{opId}` | ✅ lists, items, direct membership | One partition per list; see below |
| **Households** | `householdId` | `META` · `MEMBER:{userId}` · `LIST:{listId}` | ✅ household membership | `LIST:` rows are an index of household lists |
| **Users** | `userId` | `PROFILE` · `PASSKEY:{sha256(credentialId)}` | ✅ | Role (`User`/`SystemAdmin`), status (`Active`/`PendingApproval`/`Disabled`/`Deleting`), `IdentityKey`; passkey rows: public key, sign counter, AAGUID, device label (≤ 10) |
| **UserIdentities** | `{provider}:{sha256(provider:subject)}` or `email:{emailHash}` | `ID` | ✅ (identity → user) | Insert-only (`AddEntity`), one partition per identity |
| **Sessions** | `userId` · `WEBAUTHN` | `sessionId` · `challengeId` | ✅ | Refresh-token hashes (current + previous), expiry; `WEBAUTHN`: one-time passkey challenges (5 min) |
| **UserLists** | `userId` | `listId` | ❌ index | Discovery + per-user favourite flag |
| **UserHouseholds** | `userId` | `householdId` | ❌ index | Discovery |
| **Invitations** | `sha256(token)` / `R:{emailHash}` / `T:{targetId}` | `INVITATION` / `tokenHash` | ✅ main row | Raw token never stored; `R:`/`T:` partitions are indexes |
| **ProductHistory** | `U:{userId}` or `H:{householdId}` | base64url(normalized name) | ✅ | Bounded to `productHistorySize` (LRU eviction) |
| **ShoppingHistory** | `{listId}:{yyyy}` | `{invertedTicks:D19}_{tripId}` | ✅ | Newest first; year partitions keep partitions bounded |
| **PushSubscriptions** | `userId` | `deviceId` | ✅ | Endpoint must be a known push service host |
| **UserPreferences** | `userId` | `PREFERENCES` | ✅ | Language, categories (JSON, ≤ 40) |
| **NotificationPreferences** | `userId` | `GLOBAL` · `LIST:{listId}` · `DAILY` | ✅ | Flags, per-list mute, daily delivery counter |
| **AllowedUsers** | `ALLOWLIST` | `sha256(email)` | ✅ | Registration allowlist; optional one-time passkey setup link (`PasskeySetupHash`, expiry) |
| **Configuration** | `SYSTEM` | `RegistrationMode` · `Limits` · `UserCount` | ✅ | Runtime config (no secrets); cached 60 s |
| **Maintenance** | due day `yyyyMMdd` | `{kind}:{key}` | ✅ (work queue) | Expiry index: `cleanup-list`, `purge-list`, `expire-invitation` |

## The list partition

```
PK = 7f3c…            RowKey order: ITEM: < MEMBER: < META < NOTIFY < OP:
├─ ITEM:a1…           item (tombstone when IsDeleted; Version = list version of last change)
├─ ITEM:b2…
├─ MEMBER:u1          { Role: owner|editor|viewer, DisplayName, JoinedAt }
├─ MEMBER:u2
├─ META               { Name, Colour, Icon, Currency, HouseholdId, OwnerId, Version, PurgedThroughVersion,
│                       IsArchived, IsDeleted, LastCleanupAt }  ← optimistic lock for the partition
├─ NOTIFY             { PendingSince, LastEnqueuedAt, CountsJson }  ← notification outbox
└─ OP:9c…             { Status, Code, Version, CreatedAt }  ← idempotency record
```

- `RowKey lt 'OP:'` loads the working set (META, items, members, outbox) without idempotency rows.
- Delta query: `RowKey ge 'ITEM:' and RowKey lt 'MEMBER;' and (Version gt {since} or RowKey ge 'MEMBER:')`
  → changed items + all members in one request.
- Size bounds: ≤ 300 active items, ≤ 20 members, tombstones and OP rows ≤ retention window.

## Item fields

`Name` (≤ 80), `NormalizedName` (NFD, no diacritics, lower-case — same algorithm on client and server),
`QuantityMilli` (1 = 0.001 unit), `Unit` (`pcs kg g l ml pack bottle can box bunch`), `CategoryId`,
`Note` (≤ 300), `Priority` (0/1), `EstimatedPriceMinor` (cents), `IsPurchased`, `PurchasedBy/At`,
`CreatedBy/At`, `UpdatedAt`, `SortOrder`, `Version`, `IsDeleted`, `DeletedAt`, `SchemaVersion`.

## Categories

Default categories are defined in the client (`data/categories.ts`, translated). Custom categories
and ordering are stored per user in `UserPreferences.CategoriesJson` (≤ 40 entries) — a separate
table would add requests without adding a query pattern.

## Schema evolution

Entities carry `SchemaVersion`. Readers use defaults for missing properties
(`GetString(...) ?? default`), so adding a property needs no migration. Breaking changes: write the
new shape with a higher `SchemaVersion`, read both, and migrate lazily on write.
