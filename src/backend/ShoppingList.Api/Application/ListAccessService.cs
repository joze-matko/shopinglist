using ShoppingList.Api.Contracts;
using ShoppingList.Api.Infrastructure;
using ShoppingList.Api.Storage;

namespace ShoppingList.Api.Application;

public static class Roles
{
    public const string Owner = "owner";
    public const string Editor = "editor";
    public const string Viewer = "viewer";

    public static int Rank(string? role) => role switch { Owner => 3, Editor => 2, Viewer => 1, _ => 0 };
    public static string Max(string? a, string? b) => Rank(a) >= Rank(b) ? a ?? Viewer : b ?? Viewer;
    public static bool IsValidListRole(string? role) => role is Owner or Editor or Viewer;
}

/// <summary>Per-request cache so a single request never repeats the same authorization lookup.</summary>
public sealed class AccessCache
{
    public System.Collections.Concurrent.ConcurrentDictionary<string, HouseholdPartition> Households { get; } = new();
    public List<UserListEntity>? UserLists { get; set; }
}

public sealed record ListAccess(ListMeta Meta, string Role);

/// <summary>
/// Authoritative authorization. Rules:
///  • direct membership: MEMBER:{userId} row in the list partition (owner | editor | viewer);
///  • household lists (META.HouseholdId set): household owner ⇒ owner, household member ⇒ editor;
///  • the effective role is the higher of both; deleted lists grant nothing;
///  • the UserLists/UserHouseholds indexes are never consulted for access decisions.
/// Knowing a list id grants nothing.
/// </summary>
public sealed class ListAccessService(IShoppingListRepository lists, IHouseholdRepository households)
{
    public async Task<HouseholdPartition?> GetHouseholdAsync(string householdId, AccessCache? cache, CancellationToken ct)
    {
        if (cache is not null && cache.Households.TryGetValue(householdId, out var cached)) return cached.Exists ? cached : null;
        var h = await households.LoadAsync(householdId, ct);
        if (cache is not null) cache.Households[householdId] = h;
        return h.Exists ? h : null;
    }

    public async Task<string?> ResolveRoleAsync(string userId, ListMeta? meta, ListMember? member, AccessCache? cache, CancellationToken ct)
    {
        if (meta is null || meta.IsDeleted) return null;
        var role = member?.Role;
        if (meta.HouseholdId is not null && Roles.Rank(role) < Roles.Rank(Roles.Owner))
        {
            var h = await GetHouseholdAsync(meta.HouseholdId, cache, ct);
            if (h is not null && h.Members.TryGetValue(userId, out var hm))
                role = Roles.Max(role, hm.Role == "owner" ? Roles.Owner : Roles.Editor);
        }
        return role;
    }

    public async Task<ListAccess?> GetAsync(string userId, string listId, AccessCache? cache, CancellationToken ct)
    {
        var (meta, member) = await lists.LoadAccessAsync(listId, userId, ct);
        var role = await ResolveRoleAsync(userId, meta, member, cache, ct);
        return role is null ? null : new ListAccess(meta!, role);
    }

    /// <summary>Throws 404 when the caller has no access (existence is not revealed) and 403 when the role is insufficient.</summary>
    public async Task<ListAccess> RequireAsync(string userId, string listId, string minimumRole, CancellationToken ct)
    {
        Keys.RequireId(listId, "listId");
        var access = await GetAsync(userId, listId, null, ct) ?? throw ApiException.NotFound();
        if (Roles.Rank(access.Role) < Roles.Rank(minimumRole)) throw ApiException.Forbidden();
        return access;
    }

    /// <summary>Direct members plus (for household lists) household members, de-duplicated (direct wins).</summary>
    public async Task<List<MemberDto>> BuildMembersAsync(ListMeta meta, IEnumerable<ListMember> direct, AccessCache? cache, CancellationToken ct)
    {
        var result = direct.ToDictionary(m => m.UserId, m => new MemberDto(m.UserId, m.DisplayName, m.Role, "direct"));
        if (meta.HouseholdId is not null)
        {
            var h = await GetHouseholdAsync(meta.HouseholdId, cache, ct);
            if (h is not null)
                foreach (var hm in h.Members.Values)
                {
                    var role = hm.Role == "owner" ? Roles.Owner : Roles.Editor;
                    if (result.TryGetValue(hm.UserId, out var existing))
                    {
                        if (Roles.Rank(role) > Roles.Rank(existing.Role)) result[hm.UserId] = existing with { Role = role };
                    }
                    else result[hm.UserId] = new MemberDto(hm.UserId, hm.DisplayName, role, "household");
                }
        }
        return [.. result.Values.OrderByDescending(m => Roles.Rank(m.Role)).ThenBy(m => m.DisplayName, StringComparer.CurrentCultureIgnoreCase)];
    }
}
