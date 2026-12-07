# Azure Table Storage — design rules

Table Storage is the only server-side database. These rules are enforced in code review; the
reasoning behind each is in [storage-model](storage-model.md) and [concurrency](concurrency.md).

## Platform facts we design around

| Fact | Consequence in this project |
|---|---|
| Only `PartitionKey` + `RowKey` are indexed | Every query is a point read, a partition query or a RowKey-range query. No query filters on a non-key property without a PartitionKey. |
| Entity group transactions (EGT): ≤ 100 operations, one partition, ≤ 4 MB | Everything that must change atomically lives in one partition (the list partition). Larger batches are chunked deliberately. |
| Optimistic concurrency via ETag | Every read-modify-write uses the ETag (`UpdateReplace` with ETag / `Add`). No unconditional overwrite of shared state. |
| ≤ 15 discrete comparisons per filter | Multi-key lookups (OP records) are chunked to 12 keys per query. |
| Keys must not contain `/ \ # ?` or control characters, ≤ 1 KiB | `:` is the separator; client ids are validated (`[A-Za-z0-9_-]{1,64}`). |
| Entity ≤ 1 MB, property ≤ 64 KiB, ≤ 255 properties | JSON properties are bounded (trip items ≤ 300, categories ≤ 40, outbox ≤ 20 actors). |
| No server-side TTL | Expiry is handled by the `Maintenance` expiry index (no scans). |
| Billing is per transaction (≈ €0.0003 / 10k in West Europe, all operation types) | Polling uses cheap point/partition queries and ETag/304; no scans on hot paths. |
| Cross-partition writes are not atomic | Writes are ordered authoritative-first; secondary rows are repairable ([access patterns](access-patterns.md#cross-partition-writes)). |

## Rules

1. **Design from access patterns.** Add a table or row type only with the query that needs it.
2. **No full table scans on ordinary paths.** Allowed scans: admin user list/stats (bounded by
   `MaxUsers`, admin-only) and backups (weekly, offline).
3. **Authoritative vs. index.** Authorization reads only authoritative rows (`MEMBER:` rows in the list
   or household partition). `UserLists` and `UserHouseholds` are discovery indexes and are repaired
   when found stale.
4. **ETag on every shared write.** List partitions use META as the lock: every EGT contains an
   `UpdateReplace(META, etag)`.
5. **Bounded retries with jitter** on 412/409 (`ListWriter.MaxAttempts = 10`, max 2 s delay); after
   that the API returns `503 busy` and the (idempotent) client retries.
6. **Idempotency.** Client operations carry `opId`; an `OP:{opId}` row is written in the same EGT as the
   change. Retries return the recorded outcome.
7. **Integers for money and quantities** (`EstimatedPriceMinor`, `QuantityMilli`). No floating point.
8. **UTC everywhere** (`DateTimeOffset`).
9. **Schema version** on every entity (`SchemaVersion`); readers tolerate missing properties so new
   fields roll out without migrations.
10. **Never log** item names, notes, tokens or emails. Log ids and counts.
11. **Hash before keying** sensitive values: email (`sha256("email:"+normalized)`), provider subject,
    invitation tokens, refresh-token secrets.
12. **Azure SDK types stay in `Storage/`**; DTOs never expose `TableEntity`/`ETag`.

## Why not Cosmos DB / SQL?

Explicitly out of scope (cost and constraints). Cosmos DB Table API was also excluded. Table Storage
covers the workload because every hot query is keyed by list, user or household.
