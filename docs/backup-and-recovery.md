# Backup and recovery

## What protects the data

| Layer | Protects against |
|---|---|
| Storage LRS (3 synchronous copies in one datacenter) | Disk/server failure |
| Weekly logical backup to the private `backups` container (`Backup__Enabled=true`) | Application bugs, accidental deletion, bad migrations |
| Blob soft delete (7 days) | Accidental deletion of backups |
| Lifecycle policy (Cool after 14 days, delete after 90) | Cost growth |

Not covered: loss of the whole region/datacenter (LRS). For that, switch the account to ZRS/GRS
(≈ 2× storage price; still cents at this scale) or copy backups to another region.

## Backup format

`backups/{yyyyMMdd-HHmmss}/{Table}.jsonl.gz` — one JSON object per entity with type-preserving values
(`["l","…"]` for Int64, `["t","…"]` for DateTimeOffset, …) and `manifest.json` with entity counts.
Tables are exported one after another: there is **no cross-table point-in-time consistency** (Table
Storage has no snapshots). The model tolerates this because indexes are repairable and authoritative
rows are self-contained per partition.

## Commands

```bash
# Local (Azurite)
npm run backup                     # create
dotnet run --project src/tools/ShoppingList.Tools -- backups      # list
npm run restore -- 20261207-184507 # restore (upsert) a backup; default = latest

# Azure (uses your Azure CLI login via DefaultAzureCredential; you need Storage Blob Data Reader +
# Storage Table Data Contributor on the account)
export STORAGE_ACCOUNT_NAME=stshoplist…
dotnet run --project src/tools/ShoppingList.Tools -- backup
dotnet run --project src/tools/ShoppingList.Tools -- restore 20261207-184507 --i-know-this-is-production
```

Restore **upserts** entities (rows with the same keys are overwritten, newer rows that are not in the
backup stay). For a clean restore into an empty account run `reset` first (emulator) or restore into a
new storage account and point the Function App at it.

## Tested

`MaintenanceAndBackupTests.Backup_and_restore_round_trip` (Azurite): creates a list with items, backs
up, deletes the list partition, restores, verifies names (incl. diacritics), quantities and prices, and
that new writes succeed on the restored data (versions/ETags intact). Type round-trip of every
property type is tested separately. Backup and restore were also run manually against Azurite with
the tools console.

## Recovery runbook

1. Disable writes if data is being corrupted: Admin → Registration `Disabled` does not stop existing
   users — stop the Function App (`az functionapp stop`) instead.
2. Pick the backup (`backups`), restore it (into a new account for safety if possible).
3. Start the app. Restore raises every list's version and purge watermark, so all clients receive full
   snapshots (no stale deltas).
4. Operations still queued on clients are sent and applied. Changes the server had already
   acknowledged after the backup was taken are **lost** (recovery point = last backup, up to 7 days).
