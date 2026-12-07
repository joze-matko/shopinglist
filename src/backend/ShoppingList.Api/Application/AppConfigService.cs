using System.Globalization;
using ShoppingList.Api.Infrastructure;
using ShoppingList.Api.Storage;

namespace ShoppingList.Api.Application;

public enum RegistrationMode { Disabled, Allowlist, InvitationOnly, Public }

/// <summary>Application limits (configurable at runtime by administrators, stored in the Configuration table).</summary>
public sealed record Limits
{
    public int MaxUsers { get; init; } = 50;
    public int HouseholdsPerUser { get; init; } = 5;
    public int ListsPerUser { get; init; } = 50;
    public int ItemsPerList { get; init; } = 300;
    public int MembersPerList { get; init; } = 20;
    public int ProductHistorySize { get; init; } = 1000;
    public int ShoppingHistoryRetentionDays { get; init; } = 365;
    public int ChangeRetentionDays { get; init; } = 30;
    public int IdempotencyRetentionDays { get; init; } = 30;
    public int PushSubscriptionsPerUser { get; init; } = 10;
    public int NotificationsPerUserPerDay { get; init; } = 50;
    public int MaxRequestBytes { get; init; } = 256 * 1024;
    public int SyncBatchSize { get; init; } = 100;
    public int InvitationExpiryDays { get; init; } = 7;
    public int ActiveListPollSeconds { get; init; } = 20;
    public int DashboardPollSeconds { get; init; } = 90;

    public Dictionary<string, int> ToDictionary() => typeof(Limits).GetProperties()
        .Where(p => p.PropertyType == typeof(int))
        .ToDictionary(p => char.ToLowerInvariant(p.Name[0]) + p.Name[1..], p => (int)p.GetValue(this)!);

    public static Limits FromDictionary(IDictionary<string, int> values, Limits baseline)
    {
        var copy = baseline with { };
        foreach (var p in typeof(Limits).GetProperties().Where(p => p.PropertyType == typeof(int)))
        {
            var key = char.ToLowerInvariant(p.Name[0]) + p.Name[1..];
            if (values.TryGetValue(key, out var v)) p.SetValue(copy, Math.Clamp(v, 0, 100_000_000));
        }
        return copy;
    }
}

/// <summary>Reads configuration with a short in-memory cache (avoids a storage read on every request).</summary>
public sealed class AppConfigService(IConfigurationRepository repo, TimeProvider clock)
{
    private const string ModeKey = "RegistrationMode";
    private const string LimitsKey = "Limits";
    private const string UserCountKey = "UserCount";
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(60);

    private (RegistrationMode Mode, Limits Limits, DateTimeOffset LoadedAt)? _cache;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public async Task<(RegistrationMode Mode, Limits Limits)> GetAsync(CancellationToken ct)
    {
        var c = _cache;
        if (c is not null && clock.GetUtcNow() - c.Value.LoadedAt < CacheFor) return (c.Value.Mode, c.Value.Limits);
        await _lock.WaitAsync(ct);
        try
        {
            var all = await repo.GetAllAsync(ct);
            var mode = Enum.TryParse<RegistrationMode>(all.FirstOrDefault(e => e.RowKey == ModeKey)?.Value, out var m) ? m : RegistrationMode.Allowlist;
            var limits = new Limits();
            var json = all.FirstOrDefault(e => e.RowKey == LimitsKey)?.Value;
            if (!string.IsNullOrEmpty(json)) limits = Limits.FromDictionary(Json.Deserialize<Dictionary<string, int>>(json) ?? [], limits);
            _cache = (mode, limits, clock.GetUtcNow());
            return (mode, limits);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<Limits> LimitsAsync(CancellationToken ct) => (await GetAsync(ct)).Limits;

    public async Task UpdateAsync(RegistrationMode? mode, Dictionary<string, int>? limits, string updatedBy, CancellationToken ct)
    {
        if (mode is not null) await repo.SetAsync(ModeKey, mode.Value.ToString(), updatedBy, ct);
        if (limits is not null)
        {
            var merged = Limits.FromDictionary(limits, await LimitsAsync(ct));
            await repo.SetAsync(LimitsKey, Json.Serialize(merged.ToDictionary()), updatedBy, ct);
        }
        _cache = null;
    }

    /// <summary>Reserves a registration slot against MaxUsers using an ETag-protected counter.</summary>
    public async Task<bool> TryReserveUserSlotAsync(int maxUsers, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var e = await repo.GetAsync(UserCountKey, ct) ?? new ConfigEntity { RowKey = UserCountKey, Value = "0" };
            var count = int.Parse(e.Value, CultureInfo.InvariantCulture);
            if (count >= maxUsers) return false;
            e.Value = (count + 1).ToString(CultureInfo.InvariantCulture);
            e.UpdatedAt = clock.GetUtcNow();
            if (await repo.TrySetAsync(e, ct)) return true;
            await Task.Delay(Random.Shared.Next(10, 60) * (attempt + 1), ct);
        }
        throw ApiException.Conflict();
    }

    public async Task ReleaseUserSlotAsync(CancellationToken ct)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var e = await repo.GetAsync(UserCountKey, ct);
            if (e is null) return;
            var count = int.Parse(e.Value, CultureInfo.InvariantCulture);
            e.Value = Math.Max(0, count - 1).ToString(CultureInfo.InvariantCulture);
            if (await repo.TrySetAsync(e, ct)) return;
        }
    }

    public async Task<int> RegisteredUsersAsync(CancellationToken ct) =>
        int.Parse((await repo.GetAsync(UserCountKey, ct))?.Value ?? "0", CultureInfo.InvariantCulture);
}
