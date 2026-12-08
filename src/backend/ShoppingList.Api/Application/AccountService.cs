using Azure.Data.Tables;
using Microsoft.Extensions.Logging;
using ShoppingList.Api.Contracts;
using ShoppingList.Api.Infrastructure;
using ShoppingList.Api.Storage;

namespace ShoppingList.Api.Application;

/// <summary>Profile, GDPR export and account deletion.</summary>
public sealed class AccountService(
    IUserRepository users,
    IUserIdentityRepository identities,
    ISessionRepository sessions,
    IPasskeyRepository passkeys,
    IMembershipIndexRepository index,
    IShoppingListRepository lists,
    IHouseholdRepository households,
    IUserPreferencesRepository prefs,
    IPushSubscriptionRepository push,
    IProductHistoryRepository products,
    IMaintenanceRepository maintenance,
    ListAccessService access,
    ListWriter writer,
    HistoryService history,
    AppConfigService config,
    Auth.UserStatusCache userCache,
    TimeProvider clock,
    ILogger<AccountService> logger)
{
    public async Task<MeDto> GetMeAsync(CurrentUser user, CancellationToken ct)
    {
        var u = await users.GetAsync(user.UserId, ct) ?? throw ApiException.Unauthorized();
        return new MeDto(u.UserId, u.DisplayName, u.Email, u.Role == "SystemAdmin", u.PreferredLanguage, u.RegistrationDate);
    }

    /// <summary>Machine-readable export of the user's personal data and the lists they can access.</summary>
    public async Task<object> ExportAsync(CurrentUser user, CancellationToken ct)
    {
        var u = await users.GetAsync(user.UserId, ct) ?? throw ApiException.Unauthorized();
        var exportedLists = new List<object>();
        foreach (var entry in await index.GetUserListsAsync(user.UserId, ct))
        {
            var acc = await access.GetAsync(user.UserId, entry.RowKey, null, ct);
            if (acc is null) continue;
            var (items, members) = await lists.LoadChangesAsync(entry.RowKey, 0, ct);
            exportedLists.Add(new
            {
                list = SyncService.ToMetaDto(acc.Meta, acc.Role, entry.IsFavourite),
                items = items.Select(SyncService.ToItemDto),
                members = members.Select(m => new { m.UserId, m.DisplayName, m.Role }),
            });
        }
        var p = await prefs.GetAsync(user.UserId, ct);
        return new
        {
            exportedAt = clock.GetUtcNow(),
            profile = new { u.UserId, u.DisplayName, u.Email, u.PreferredLanguage, u.Role, u.Status, u.RegistrationDate, u.LastLoginDate },
            preferences = new { p?.PreferredLanguage, categories = p?.CategoriesJson is null ? null : Json.Deserialize<List<CategoryDto>>(p.CategoriesJson) },
            notificationSettings = PreferencesService.ToSettings(await prefs.GetNotificationRowsAsync(user.UserId, ct)),
            sessions = (await sessions.ListAsync(user.UserId, ct)).Select(s => new { s.CreatedAt, s.LastUsedAt, s.ExpiresAt, s.Device }),
            passkeys = (await passkeys.ListAsync(user.UserId, ct)).Select(k => new { k.Name, k.CreatedAt, k.LastUsedAt }),
            pushDevices = (await push.ListAsync(user.UserId, ct)).Select(s => new { deviceId = s.RowKey, s.Platform, s.CreatedAt, s.LastSuccessfulDeliveryAt }),
            households = (await index.GetUserHouseholdsAsync(user.UserId, ct)).Select(h => new { h.HouseholdId, h.HouseholdName, h.MembershipRole, h.JoinedAt }),
            lists = exportedLists,
            productHistory = await history.GetProductHistoryAsync(user.UserId, ct),
        };
    }

    /// <summary>
    /// Deletes the account. Shared lists and households are handed over to the longest-standing remaining
    /// member (owners first, then editors); private ones are deleted. Items created by the user in shared
    /// lists remain, referencing only the pseudonymous user id.
    /// </summary>
    public async Task DeleteAsync(CurrentUser user, CancellationToken ct)
    {
        var u = await users.GetAsync(user.UserId, ct) ?? throw ApiException.Unauthorized();
        u.Status = "Deleting"; // blocks sign-in and API access immediately (cache invalidated below)
        try { await users.UpdateAsync(u, ct); } catch (ConcurrencyException) { }
        userCache.Invalidate(user.UserId);

        foreach (var entry in await index.GetUserListsAsync(user.UserId, ct)) await LeaveOrDeleteListAsync(user.UserId, entry.RowKey, ct);
        foreach (var entry in await index.GetUserHouseholdsAsync(user.UserId, ct)) await LeaveOrDeleteHouseholdAsync(user.UserId, entry.HouseholdId, ct);

        await sessions.DeleteAllAsync(user.UserId, ct);
        foreach (var k in await passkeys.ListAsync(user.UserId, ct)) await passkeys.DeleteAsync(user.UserId, k.RowKey[Keys.PasskeyPrefix.Length..], ct);
        foreach (var s in await push.ListAsync(user.UserId, ct)) await push.DeleteAsync(user.UserId, s.RowKey, ct);
        await prefs.DeleteAsync(user.UserId, ct);
        await prefs.DeleteAllNotificationRowsAsync(user.UserId, ct);
        await products.DeleteScopeAsync(Keys.ProductScopeUser(user.UserId), ct);
        await index.DeleteAllForUserAsync(user.UserId, ct);
        if (!string.IsNullOrEmpty(u.IdentityKey)) await identities.DeleteAsync(u.IdentityKey, ct);
        var emailIndex = await identities.FindAsync("email:" + u.EmailHash, ct);
        if (emailIndex?.UserId == user.UserId) await identities.DeleteAsync("email:" + u.EmailHash, ct);
        await users.DeleteAsync(user.UserId, ct);
        await config.ReleaseUserSlotAsync(ct);
        userCache.Invalidate(user.UserId);
        logger.LogInformation("Account {UserId} deleted", user.UserId);
    }

    private async Task LeaveOrDeleteListAsync(string userId, string listId, CancellationToken ct)
    {
        string? deletedHousehold = null;
        var deleted = false;
        await writer.ExecuteAsync(listId, p =>
        {
            deleted = false;
            if (p.Meta!.IsDeleted || !p.Members.TryGetValue(userId, out var me)) return null;
            var others = p.Members.Values.Where(m => m.UserId != userId).ToList();
            var actions = new List<TableTransactionAction> { new(TableTransactionActionType.Delete, new TableEntity(listId, Keys.Member(userId)), Azure.ETag.All) };
            p.Meta.Version++;
            if (me.Role == Roles.Owner && others.All(o => o.Role != Roles.Owner))
            {
                var heir = others.OrderByDescending(o => Roles.Rank(o.Role)).ThenBy(o => o.JoinedAt).FirstOrDefault();
                if (heir is not null)
                {
                    heir.Role = Roles.Owner;
                    heir.Version = p.Meta.Version;
                    p.Meta.OwnerId = heir.UserId;
                    actions.Add(new(TableTransactionActionType.UpdateReplace, heir.ToTable(listId), Azure.ETag.All));
                }
                else if (p.Meta.HouseholdId is null)
                {
                    p.Meta.IsDeleted = true;
                    p.Meta.DeletedAt = clock.GetUtcNow();
                    deleted = true;
                }
                // Household list without other direct members: household members keep access.
            }
            if (p.Meta.OwnerId == userId && !deleted) p.Meta.OwnerId = p.Members.Values.FirstOrDefault(m => m.UserId != userId && m.Role == Roles.Owner)?.UserId ?? "";
            deletedHousehold = p.Meta.HouseholdId;
            return actions;
        }, ct);
        if (deleted)
        {
            if (deletedHousehold is not null) await households.RemoveListAsync(deletedHousehold, listId, ct);
            await maintenance.ScheduleAsync(clock.GetUtcNow().AddDays(1), "purge-list", listId, ct);
        }
    }

    private async Task LeaveOrDeleteHouseholdAsync(string userId, string householdId, CancellationToken ct)
    {
        var h = await households.LoadAsync(householdId, ct);
        if (!h.Exists || !h.Members.TryGetValue(userId, out var me)) return;
        var others = h.Members.Values.Where(m => m.UserId != userId).OrderBy(m => m.JoinedAt).ToList();
        if (me.Role == "owner" && others.Count > 0)
        {
            var heir = others[0];
            await households.UpsertMemberAsync(householdId, heir with { Role = "owner" }, ct);
            h.OwnerId = heir.UserId;
            try { await households.UpdateMetaAsync(h, ct); } catch (ConcurrencyException) { }
            await index.UpsertUserHouseholdAsync(heir.UserId, new UserHouseholdEntity { HouseholdId = householdId, HouseholdName = h.Name ?? "", MembershipRole = "owner", JoinedAt = heir.JoinedAt }, ct);
        }
        if (others.Count == 0)
        {
            // Last member: the household and its lists are deleted.
            foreach (var listId in h.ListIds)
            {
                await writer.ExecuteAsync(listId, p =>
                {
                    if (p.Meta!.IsDeleted) return null;
                    p.Meta.IsDeleted = true;
                    p.Meta.DeletedAt = clock.GetUtcNow();
                    p.Meta.Version++;
                    return [];
                }, ct);
                await maintenance.ScheduleAsync(clock.GetUtcNow().AddDays(1), "purge-list", listId, ct);
            }
            await products.DeleteScopeAsync(Keys.ProductScopeHousehold(householdId), ct);
            await households.DeleteAsync(h, ct);
        }
        else await households.RemoveMemberAsync(householdId, userId, ct);
    }
}
