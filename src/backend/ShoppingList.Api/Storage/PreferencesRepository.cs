using Azure;
using Azure.Data.Tables;

namespace ShoppingList.Api.Storage;

public interface IUserPreferencesRepository
{
    Task<UserPreferencesEntity?> GetAsync(string userId, CancellationToken ct);
    Task UpsertAsync(string userId, UserPreferencesEntity prefs, CancellationToken ct);
    Task DeleteAsync(string userId, CancellationToken ct);

    /// <summary>All notification preference rows of a user (GLOBAL, LIST:*, DAILY) in one query.</summary>
    Task<List<NotificationPreferenceEntity>> GetNotificationRowsAsync(string userId, CancellationToken ct);
    Task UpsertNotificationRowAsync(NotificationPreferenceEntity row, CancellationToken ct);
    Task DeleteNotificationRowAsync(string userId, string rowKey, CancellationToken ct);
    /// <summary>Conditional increment of the daily counter. Returns false on concurrent change.</summary>
    Task<bool> TryUpdateDailyAsync(NotificationPreferenceEntity row, CancellationToken ct);
    Task DeleteAllNotificationRowsAsync(string userId, CancellationToken ct);
}

public sealed class PreferencesRepository(TableStore store) : IUserPreferencesRepository
{
    private TableClient Prefs => store[Tables.UserPreferences];
    private TableClient Notif => store[Tables.NotificationPreferences];

    public async Task<UserPreferencesEntity?> GetAsync(string userId, CancellationToken ct)
    {
        var r = await Prefs.GetEntityIfExistsAsync<UserPreferencesEntity>(userId, Keys.Preferences, cancellationToken: ct);
        return r.HasValue ? r.Value : null;
    }

    public Task UpsertAsync(string userId, UserPreferencesEntity prefs, CancellationToken ct)
    {
        prefs.PartitionKey = userId;
        prefs.RowKey = Keys.Preferences;
        return Prefs.UpsertEntityAsync(prefs, TableUpdateMode.Replace, ct);
    }

    public async Task DeleteAsync(string userId, CancellationToken ct) => await Prefs.DeleteEntityAsync(userId, Keys.Preferences, ETag.All, ct);

    public async Task<List<NotificationPreferenceEntity>> GetNotificationRowsAsync(string userId, CancellationToken ct)
    {
        var list = new List<NotificationPreferenceEntity>();
        await foreach (var e in Notif.QueryAsync<NotificationPreferenceEntity>(x => x.PartitionKey == userId, cancellationToken: ct)) list.Add(e);
        return list;
    }

    public Task UpsertNotificationRowAsync(NotificationPreferenceEntity row, CancellationToken ct) => Notif.UpsertEntityAsync(row, TableUpdateMode.Replace, ct);

    public async Task DeleteNotificationRowAsync(string userId, string rowKey, CancellationToken ct) => await Notif.DeleteEntityAsync(userId, rowKey, ETag.All, ct);

    public async Task<bool> TryUpdateDailyAsync(NotificationPreferenceEntity row, CancellationToken ct)
    {
        try
        {
            if (row.ETag == default) await Notif.AddEntityAsync(row, ct);
            else await Notif.UpdateEntityAsync(row, row.ETag, TableUpdateMode.Replace, ct);
            return true;
        }
        catch (RequestFailedException ex) when (ex.Status is 409 or 412)
        {
            return false;
        }
    }

    public async Task DeleteAllNotificationRowsAsync(string userId, CancellationToken ct)
    {
        foreach (var r in await GetNotificationRowsAsync(userId, ct)) await Notif.DeleteEntityAsync(userId, r.RowKey, ETag.All, ct);
    }
}
