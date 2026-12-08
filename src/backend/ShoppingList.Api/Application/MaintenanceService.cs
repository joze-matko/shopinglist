using Azure;
using Azure.Data.Tables;
using Microsoft.Extensions.Logging;
using ShoppingList.Api.Storage;

namespace ShoppingList.Api.Application;

/// <summary>
/// Retention and cleanup driven by the Maintenance expiry index (no table scans):
///  • cleanup-list: removes tombstones older than ChangeRetentionDays (raising META.PurgedThroughVersion so
///    older clients resync fully), OP records older than IdempotencyRetentionDays and expired trips;
///  • purge-list: physically deletes a deleted list (partition + trips) after the grace period;
///  • expire-invitation: removes expired invitations and their index rows.
/// </summary>
public sealed class MaintenanceService(
    IMaintenanceRepository maintenance,
    IShoppingListRepository lists,
    IInvitationRepository invitations,
    ITripRepository trips,
    ListWriter writer,
    AppConfigService config,
    IPasskeyRepository passkeys,
    TimeProvider clock,
    ILogger<MaintenanceService> logger)
{
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var due = await maintenance.GetDueAsync(clock.GetUtcNow(), ct);
        var done = 0;
        foreach (var task in due)
        {
            try
            {
                switch (task.Kind)
                {
                    case "cleanup-list": await CleanupListAsync(task.Key, ct); break;
                    case "purge-list": await PurgeListAsync(task.Key, ct); break;
                    case "expire-invitation": await ExpireInvitationAsync(task.Key, ct); break;
                }
                await maintenance.CompleteAsync(task, ct);
                done++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Left in place: retried on the next run (tasks are idempotent).
                logger.LogWarning(ex, "Maintenance task {Kind} failed", task.Kind);
            }
        }
        try
        {
            var purged = await passkeys.PurgeExpiredChallengesAsync(clock.GetUtcNow(), ct);
            if (purged > 0) logger.LogInformation("Purged {Count} expired passkey challenges", purged);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Purging expired passkey challenges failed");
        }
        logger.LogInformation("Maintenance completed {Done}/{Due} tasks", done, due.Count);
        return done;
    }

    public async Task CleanupListAsync(string listId, CancellationToken ct)
    {
        var limits = await config.LimitsAsync(ct);
        var now = clock.GetUtcNow();
        var tombstoneCutoff = now.AddDays(-limits.ChangeRetentionDays);
        var opCutoff = now.AddDays(-limits.IdempotencyRetentionDays);

        var tombstones = await lists.QueryAsync(listId,
            $"RowKey ge {Keys.Q(Keys.ItemPrefix)} and RowKey lt {Keys.Q(Keys.PrefixEnd(Keys.ItemPrefix))} and IsDeleted eq true and DeletedAt lt datetime'{tombstoneCutoff.UtcDateTime:yyyy-MM-ddTHH:mm:ssZ}'",
            ["RowKey", "Version"], ct);
        if (tombstones.Count > 0)
        {
            var maxVersion = tombstones.Max(e => e.GetInt64("Version") ?? 0);
            // Raise the purge watermark first (atomic with META), then delete: a client syncing in between
            // gets a full snapshot instead of a delta that silently misses deletions.
            await writer.ExecuteAsync(listId, p =>
            {
                if (p.Meta!.PurgedThroughVersion >= maxVersion) return null;
                p.Meta.PurgedThroughVersion = maxVersion;
                return [];
            }, ct);
            await lists.DeleteEntitiesAsync(listId, tombstones.Select(e => e.RowKey), ct);
        }

        var ops = await lists.QueryAsync(listId,
            $"RowKey ge {Keys.Q(Keys.OpPrefix)} and RowKey lt {Keys.Q(Keys.PrefixEnd(Keys.OpPrefix))} and CreatedAt lt datetime'{opCutoff.UtcDateTime:yyyy-MM-ddTHH:mm:ssZ}'",
            ["RowKey"], ct);
        if (ops.Count > 0) await lists.DeleteEntitiesAsync(listId, ops.Select(e => e.RowKey), ct);

        await trips.DeleteOlderThanAsync(listId, now.AddDays(-limits.ShoppingHistoryRetentionDays), ct);
    }

    public async Task PurgeListAsync(string listId, CancellationToken ct)
    {
        var all = await lists.QueryAsync(listId, "", ["RowKey", "IsDeleted"], ct);
        var meta = all.FirstOrDefault(e => e.RowKey == Keys.Meta);
        if (meta is not null && meta.GetBoolean("IsDeleted") != true) return; // restored or never deleted
        await lists.DeleteEntitiesAsync(listId, all.Where(e => e.RowKey != Keys.Meta).Select(e => e.RowKey), ct);
        await trips.DeleteOlderThanAsync(listId, DateTimeOffset.MaxValue.AddYears(-1), ct);
        if (meta is not null) await lists.DeleteEntitiesAsync(listId, [Keys.Meta], ct); // META last: the lock row goes away at the end
    }

    private async Task ExpireInvitationAsync(string tokenHash, CancellationToken ct)
    {
        var inv = await invitations.GetAsync(tokenHash, ct);
        if (inv is null) return;
        if (inv.Status == "Accepting" && inv.AcceptedAt > clock.GetUtcNow().AddDays(-1)) return; // in flight
        await invitations.RemoveIndexesAsync(inv, ct);
        await invitations.DeleteAsync(tokenHash, ct);
    }
}
