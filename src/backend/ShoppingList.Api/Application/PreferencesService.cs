using ShoppingList.Api.Contracts;
using ShoppingList.Api.Infrastructure;
using ShoppingList.Api.Storage;

namespace ShoppingList.Api.Application;

public sealed class PreferencesService(IUserPreferencesRepository prefs, IUserRepository users, Auth.UserStatusCache userCache)
{
    private static readonly HashSet<string> Languages = ["sl", "en", "de", "hr", "it"];
    private const int MaxCategories = 40;

    public async Task<PreferencesDto> GetAsync(CurrentUser user, CancellationToken ct)
    {
        var p = await prefs.GetAsync(user.UserId, ct);
        var rows = await prefs.GetNotificationRowsAsync(user.UserId, ct);
        return new PreferencesDto(
            p?.PreferredLanguage,
            string.IsNullOrEmpty(p?.CategoriesJson) ? null : Json.Deserialize<List<CategoryDto>>(p.CategoriesJson),
            ToSettings(rows));
    }

    public static NotificationSettingsDto ToSettings(List<NotificationPreferenceEntity> rows)
    {
        var g = rows.FirstOrDefault(r => r.RowKey == Keys.Global) ?? new NotificationPreferenceEntity();
        var muted = rows.Where(r => r.RowKey.StartsWith(Keys.ListPrefix, StringComparison.Ordinal) && r.Muted).Select(r => r.RowKey[Keys.ListPrefix.Length..]).ToList();
        return new NotificationSettingsDto(g.Enabled, g.ItemsAdded, g.ListChanged, g.TripCompleted, g.Invitations, g.Household, muted);
    }

    public async Task<PreferencesDto> UpdateAsync(CurrentUser user, PreferencesPatchDto patch, CancellationToken ct)
    {
        if (patch.PreferredLanguage is not null || patch.Categories is not null)
        {
            var p = await prefs.GetAsync(user.UserId, ct) ?? new UserPreferencesEntity();
            if (patch.PreferredLanguage is not null)
            {
                if (!Languages.Contains(patch.PreferredLanguage)) throw ApiException.BadRequest();
                p.PreferredLanguage = patch.PreferredLanguage;
                var u = await users.GetAsync(user.UserId, ct);
                if (u is not null && u.PreferredLanguage != patch.PreferredLanguage)
                {
                    u.PreferredLanguage = patch.PreferredLanguage;
                    try { await users.UpdateAsync(u, ct); } catch (ConcurrencyException) { }
                    userCache.Invalidate(user.UserId);
                }
            }
            if (patch.Categories is not null)
            {
                if (patch.Categories.Count > MaxCategories) throw ApiException.Limit("category_limit_reached");
                var clean = patch.Categories.Select(c => new CategoryDto(
                    Keys.IsValidId(c.Id) && c.Id.Length <= 40 ? c.Id : throw ApiException.BadRequest(),
                    TextNormalizer.Clean(c.Name, 40),
                    Payload.Icon(c.Icon),
                    Payload.Colour(c.Colour),
                    Math.Clamp(c.Order, 0, 1000),
                    c.IsCustom)).DistinctBy(c => c.Id).ToList();
                p.CategoriesJson = Json.Serialize(clean);
            }
            await prefs.UpsertAsync(user.UserId, p, ct);
        }
        if (patch.Notifications is { } n)
        {
            await prefs.UpsertNotificationRowAsync(new NotificationPreferenceEntity
            {
                PartitionKey = user.UserId, RowKey = Keys.Global, Enabled = n.Enabled, ItemsAdded = n.ItemsAdded, ListChanged = n.ListChanged,
                TripCompleted = n.TripCompleted, Invitations = n.Invitations, Household = n.Household,
            }, ct);
            var existing = await prefs.GetNotificationRowsAsync(user.UserId, ct);
            var wanted = (n.MutedLists ?? []).Where(Keys.IsValidId).Take(200).ToHashSet();
            foreach (var r in existing.Where(r => r.RowKey.StartsWith(Keys.ListPrefix, StringComparison.Ordinal) && !wanted.Contains(r.RowKey[Keys.ListPrefix.Length..])))
                await prefs.DeleteNotificationRowAsync(user.UserId, r.RowKey, ct);
            foreach (var id in wanted.Where(id => existing.All(r => r.RowKey != Keys.List(id))))
                await prefs.UpsertNotificationRowAsync(new NotificationPreferenceEntity { PartitionKey = user.UserId, RowKey = Keys.List(id), Muted = true }, ct);
        }
        return await GetAsync(user, ct);
    }
}
