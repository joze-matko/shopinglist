# Data retention

Table Storage has no TTL. Expiry uses the **Maintenance** table as an index keyed by due day; the daily
`Maintenance` timer (03:15 UTC) reads only partitions `PK <= today` (bounded to 5000 tasks per run) —
no table scans.

| Data | Retention | Mechanism |
|---|---|---|
| Item tombstones | `changeRetentionDays` (30) | `cleanup-list` task, scheduled at most once per day per *active* list (via `META.LastCleanupAt`), due after the retention window; raises `PurgedThroughVersion` first |
| Idempotency records (`OP:`) | `idempotencyRetentionDays` (30) | Same `cleanup-list` task |
| Shopping trips | `shoppingHistoryRetentionDays` (365) | Same task; year partitions |
| Deleted lists | 7 days after deletion (1 day after account deletion) | `purge-list` task deletes the partition and trips |
| Invitations | until expiry + 1 day | `expire-invitation` task deletes the row and its index rows |
| Sessions | 60 days | Expired sessions removed on the user's next sign-in |
| Product history | Bounded size (`productHistorySize`, LRU) | On write |
| Notification outbox | Until processed | Queue processor |
| Push subscriptions | Until unsubscribed or the push service returns 404/410 | On delivery |
| Accounts | Until deleted by the user (or admin) | `DELETE /api/me` |
| Backups | Latest 8 kept by the app; lifecycle rule: Cool after 14 days, delete after 90 | `BackupService`, storage lifecycle policy |
| Logs | 30 days, daily cap 0.1 GB | Log Analytics |

Known gap (accepted): tombstones created on the last active day of a list that then stays idle forever
are only purged when the list is modified again or deleted. They are small and bounded by list size.

Run maintenance manually: `npm run maintenance` (local) or the tools console with `STORAGE_ACCOUNT_NAME` set (Azure).
