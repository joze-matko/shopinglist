using Azure;
using Azure.Data.Tables;

namespace ShoppingList.Api.Storage;

/// <summary>
/// Secondary lookup indexes (UserLists, UserHouseholds). They are only used to *discover* candidates;
/// every access decision re-checks the authoritative membership rows, so a stale index entry can never
/// grant access. Stale entries are deleted when detected (repair on read).
/// </summary>
public interface IMembershipIndexRepository
{
    Task<List<UserListEntity>> GetUserListsAsync(string userId, CancellationToken ct);
    Task<int> CountUserListsAsync(string userId, CancellationToken ct);
    Task UpsertUserListAsync(string userId, string listId, CancellationToken ct);
    Task SetFavouriteAsync(string userId, string listId, bool isFavourite, CancellationToken ct);
    Task RemoveUserListAsync(string userId, string listId, CancellationToken ct);

    Task<List<UserHouseholdEntity>> GetUserHouseholdsAsync(string userId, CancellationToken ct);
    Task UpsertUserHouseholdAsync(string userId, UserHouseholdEntity entity, CancellationToken ct);
    Task RemoveUserHouseholdAsync(string userId, string householdId, CancellationToken ct);
    Task DeleteAllForUserAsync(string userId, CancellationToken ct);
}

public sealed class MembershipIndexRepository(TableStore store) : IMembershipIndexRepository
{
    private TableClient Lists => store[Tables.UserLists];
    private TableClient Households => store[Tables.UserHouseholds];

    public async Task<List<UserListEntity>> GetUserListsAsync(string userId, CancellationToken ct)
    {
        var r = new List<UserListEntity>();
        await foreach (var e in Lists.QueryAsync<UserListEntity>(x => x.PartitionKey == userId, cancellationToken: ct)) r.Add(e);
        return r;
    }

    public async Task<int> CountUserListsAsync(string userId, CancellationToken ct)
    {
        var n = 0;
        await foreach (var _ in Lists.QueryAsync<TableEntity>($"PartitionKey eq {Keys.Q(userId)}", select: ["RowKey"], cancellationToken: ct)) n++;
        return n;
    }

    public async Task UpsertUserListAsync(string userId, string listId, CancellationToken ct)
    {
        // Merge keeps the per-user favourite flag when the entry already exists (idempotent repair).
        var e = new TableEntity(userId, listId) { ["ListId"] = listId, ["AddedAt"] = DateTimeOffset.UtcNow, ["SchemaVersion"] = 1 };
        await Lists.UpsertEntityAsync(e, TableUpdateMode.Merge, ct);
    }

    public async Task SetFavouriteAsync(string userId, string listId, bool isFavourite, CancellationToken ct)
    {
        var e = new TableEntity(userId, listId) { ["ListId"] = listId, ["IsFavourite"] = isFavourite };
        await Lists.UpsertEntityAsync(e, TableUpdateMode.Merge, ct);
    }

    public async Task RemoveUserListAsync(string userId, string listId, CancellationToken ct) => await Lists.DeleteEntityAsync(userId, listId, ETag.All, ct);

    public async Task<List<UserHouseholdEntity>> GetUserHouseholdsAsync(string userId, CancellationToken ct)
    {
        var r = new List<UserHouseholdEntity>();
        await foreach (var e in Households.QueryAsync<UserHouseholdEntity>(x => x.PartitionKey == userId, cancellationToken: ct)) r.Add(e);
        return r;
    }

    public async Task UpsertUserHouseholdAsync(string userId, UserHouseholdEntity entity, CancellationToken ct)
    {
        entity.PartitionKey = userId;
        entity.RowKey = entity.HouseholdId;
        await Households.UpsertEntityAsync(entity, TableUpdateMode.Replace, ct);
    }

    public async Task RemoveUserHouseholdAsync(string userId, string householdId, CancellationToken ct) => await Households.DeleteEntityAsync(userId, householdId, ETag.All, ct);

    public async Task DeleteAllForUserAsync(string userId, CancellationToken ct)
    {
        foreach (var l in await GetUserListsAsync(userId, ct)) await RemoveUserListAsync(userId, l.RowKey, ct);
        foreach (var h in await GetUserHouseholdsAsync(userId, ct)) await RemoveUserHouseholdAsync(userId, h.RowKey, ct);
    }
}
