using Azure;
using Azure.Data.Tables;

namespace ShoppingList.Api.Storage;

public interface IConfigurationRepository
{
    Task<ConfigEntity?> GetAsync(string key, CancellationToken ct);
    Task<List<ConfigEntity>> GetAllAsync(CancellationToken ct);
    Task SetAsync(string key, string value, string updatedBy, CancellationToken ct);
    /// <summary>Conditional write used for counters (e.g. registered users).</summary>
    Task<bool> TrySetAsync(ConfigEntity entity, CancellationToken ct);

    Task<List<AllowedUserEntity>> GetAllowlistAsync(CancellationToken ct);
    Task<AllowedUserEntity?> GetAllowedAsync(string emailHash, CancellationToken ct);
    Task UpsertAllowedAsync(AllowedUserEntity entity, CancellationToken ct);
    /// <summary>Conditional update (ETag). Returns false when the entry changed or disappeared meanwhile.</summary>
    Task<bool> TryUpdateAllowedAsync(AllowedUserEntity entity, CancellationToken ct);
    Task DeleteAllowedAsync(string emailHash, CancellationToken ct);
}

public sealed class ConfigurationRepository(TableStore store) : IConfigurationRepository
{
    private TableClient Config => store[Tables.Configuration];
    private TableClient Allow => store[Tables.AllowedUsers];

    public async Task<ConfigEntity?> GetAsync(string key, CancellationToken ct)
    {
        var r = await Config.GetEntityIfExistsAsync<ConfigEntity>(Keys.SystemPartition, key, cancellationToken: ct);
        return r.HasValue ? r.Value : null;
    }

    public async Task<List<ConfigEntity>> GetAllAsync(CancellationToken ct)
    {
        var list = new List<ConfigEntity>();
        await foreach (var e in Config.QueryAsync<ConfigEntity>(x => x.PartitionKey == Keys.SystemPartition, cancellationToken: ct)) list.Add(e);
        return list;
    }

    public Task SetAsync(string key, string value, string updatedBy, CancellationToken ct) =>
        Config.UpsertEntityAsync(new ConfigEntity { PartitionKey = Keys.SystemPartition, RowKey = key, Value = value, UpdatedAt = DateTimeOffset.UtcNow, UpdatedBy = updatedBy }, TableUpdateMode.Replace, ct);

    public async Task<bool> TrySetAsync(ConfigEntity e, CancellationToken ct)
    {
        e.PartitionKey = Keys.SystemPartition;
        try
        {
            if (e.ETag == default) await Config.AddEntityAsync(e, ct);
            else await Config.UpdateEntityAsync(e, e.ETag, TableUpdateMode.Replace, ct);
            return true;
        }
        catch (RequestFailedException ex) when (ex.Status is 409 or 412)
        {
            return false;
        }
    }

    public async Task<List<AllowedUserEntity>> GetAllowlistAsync(CancellationToken ct)
    {
        var list = new List<AllowedUserEntity>();
        await foreach (var e in Allow.QueryAsync<AllowedUserEntity>(x => x.PartitionKey == Keys.AllowlistPartition, cancellationToken: ct)) list.Add(e);
        return list;
    }

    public async Task<AllowedUserEntity?> GetAllowedAsync(string emailHash, CancellationToken ct)
    {
        var r = await Allow.GetEntityIfExistsAsync<AllowedUserEntity>(Keys.AllowlistPartition, emailHash, cancellationToken: ct);
        return r.HasValue ? r.Value : null;
    }

    public Task UpsertAllowedAsync(AllowedUserEntity e, CancellationToken ct) => Allow.UpsertEntityAsync(e, TableUpdateMode.Replace, ct);

    public async Task<bool> TryUpdateAllowedAsync(AllowedUserEntity e, CancellationToken ct)
    {
        try
        {
            await Allow.UpdateEntityAsync(e, e.ETag, TableUpdateMode.Replace, ct);
            return true;
        }
        catch (RequestFailedException ex) when (ex.Status is 404 or 412)
        {
            return false;
        }
    }

    public async Task DeleteAllowedAsync(string emailHash, CancellationToken ct) => await Allow.DeleteEntityAsync(Keys.AllowlistPartition, emailHash, ETag.All, ct);
}

public interface IMaintenanceRepository
{
    Task ScheduleAsync(DateTimeOffset due, string kind, string key, CancellationToken ct);
    /// <summary>Tasks due on or before <paramref name="today"/> (reads only due day partitions).</summary>
    Task<List<MaintenanceTaskEntity>> GetDueAsync(DateTimeOffset today, CancellationToken ct);
    Task CompleteAsync(MaintenanceTaskEntity task, CancellationToken ct);
}

public sealed class MaintenanceRepository(TableStore store) : IMaintenanceRepository
{
    private TableClient Table => store[Tables.Maintenance];

    public Task ScheduleAsync(DateTimeOffset due, string kind, string key, CancellationToken ct) =>
        Table.UpsertEntityAsync(new MaintenanceTaskEntity { PartitionKey = Keys.MaintenanceDay(due), RowKey = $"{kind}:{key}", Kind = kind, Key = key, CreatedAt = DateTimeOffset.UtcNow }, TableUpdateMode.Replace, ct);

    public async Task<List<MaintenanceTaskEntity>> GetDueAsync(DateTimeOffset today, CancellationToken ct)
    {
        var list = new List<MaintenanceTaskEntity>();
        var filter = $"PartitionKey le {Keys.Q(Keys.MaintenanceDay(today))}";
        await foreach (var e in Table.QueryAsync<MaintenanceTaskEntity>(filter, maxPerPage: 1000, cancellationToken: ct))
        {
            list.Add(e);
            if (list.Count >= 5000) break; // bounded work per run; the rest is picked up next day
        }
        return list;
    }

    public async Task CompleteAsync(MaintenanceTaskEntity task, CancellationToken ct) => await Table.DeleteEntityAsync(task.PartitionKey, task.RowKey, ETag.All, ct);
}
