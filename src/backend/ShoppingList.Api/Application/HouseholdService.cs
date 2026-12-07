using ShoppingList.Api.Contracts;
using ShoppingList.Api.Infrastructure;
using ShoppingList.Api.Storage;

namespace ShoppingList.Api.Application;

/// <summary>
/// Households: a group whose members automatically get access to the household's lists
/// (owner ⇒ list owner, member ⇒ list editor). Authoritative membership lives in the household partition.
/// </summary>
public sealed class HouseholdService(
    IHouseholdRepository households,
    IMembershipIndexRepository index,
    ListAccessService access,
    AppConfigService config,
    TimeProvider clock)
{
    public async Task<List<HouseholdDto>> ListAsync(CurrentUser user, CancellationToken ct)
    {
        var result = new List<HouseholdDto>();
        foreach (var entry in await index.GetUserHouseholdsAsync(user.UserId, ct))
        {
            var h = await access.GetHouseholdAsync(entry.HouseholdId, null, ct);
            if (h is null || !h.Members.TryGetValue(user.UserId, out var me))
            {
                await index.RemoveUserHouseholdAsync(user.UserId, entry.HouseholdId, ct); // repair stale index
                continue;
            }
            result.Add(ToDto(h, me.Role));
        }
        return result;
    }

    private static HouseholdDto ToDto(HouseholdPartition h, string role) => new(
        h.HouseholdId, h.Name ?? "", role,
        [.. h.Members.Values.OrderByDescending(m => m.Role == "owner").ThenBy(m => m.DisplayName).Select(m => new HouseholdMemberDto(m.UserId, m.DisplayName, m.Role, m.JoinedAt))]);

    public async Task<HouseholdDto> CreateAsync(CurrentUser user, string name, CancellationToken ct)
    {
        var clean = TextNormalizer.Clean(name, 60);
        if (clean.Length == 0) throw ApiException.BadRequest();
        var limits = await config.LimitsAsync(ct);
        if ((await index.GetUserHouseholdsAsync(user.UserId, ct)).Count >= limits.HouseholdsPerUser) throw ApiException.Limit("household_limit_reached");
        var id = Guid.NewGuid().ToString("N");
        var now = clock.GetUtcNow();
        var owner = new HouseholdMember(user.UserId, "owner", user.DisplayName, now);
        await households.CreateAsync(id, clean, owner, ct);
        await index.UpsertUserHouseholdAsync(user.UserId, new UserHouseholdEntity { HouseholdId = id, HouseholdName = clean, MembershipRole = "owner", JoinedAt = now }, ct);
        return new HouseholdDto(id, clean, "owner", [new HouseholdMemberDto(user.UserId, user.DisplayName, "owner", now)]);
    }

    private async Task<(HouseholdPartition H, HouseholdMember Me)> RequireMemberAsync(CurrentUser user, string householdId, CancellationToken ct)
    {
        Keys.RequireId(householdId, "householdId");
        var h = await access.GetHouseholdAsync(householdId, null, ct) ?? throw ApiException.NotFound();
        return h.Members.TryGetValue(user.UserId, out var me) ? (h, me) : throw ApiException.NotFound();
    }

    public async Task RenameAsync(CurrentUser user, string householdId, string name, CancellationToken ct)
    {
        var (h, me) = await RequireMemberAsync(user, householdId, ct);
        if (me.Role != "owner") throw ApiException.Forbidden();
        var clean = TextNormalizer.Clean(name, 60);
        if (clean.Length == 0) throw ApiException.BadRequest();
        h.Name = clean;
        try
        {
            await households.UpdateMetaAsync(h, ct);
        }
        catch (ConcurrencyException)
        {
            throw ApiException.Conflict();
        }
    }

    /// <summary>The owner removes members; members may leave. The owner cannot leave (transfer happens on account deletion).</summary>
    public async Task RemoveMemberAsync(CurrentUser user, string householdId, string targetUserId, CancellationToken ct)
    {
        Keys.RequireId(targetUserId, "userId");
        var (h, me) = await RequireMemberAsync(user, householdId, ct);
        var self = targetUserId == user.UserId;
        if (!self && me.Role != "owner") throw ApiException.Forbidden();
        if (!h.Members.TryGetValue(targetUserId, out var target)) throw ApiException.NotFound();
        if (target.Role == "owner") throw ApiException.Conflict("last_owner");
        await households.RemoveMemberAsync(householdId, targetUserId, ct);
        await index.RemoveUserHouseholdAsync(targetUserId, householdId, ct);
    }
}
