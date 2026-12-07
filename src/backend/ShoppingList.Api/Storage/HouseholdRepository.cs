using Azure;
using Azure.Data.Tables;

namespace ShoppingList.Api.Storage;

/// <summary>
/// Households table, PK = HouseholdId: META, MEMBER:{userId} (authoritative membership) and
/// LIST:{listId} (index of household-owned lists). One partition query returns the whole household.
/// </summary>
public sealed class HouseholdPartition
{
    public string HouseholdId { get; init; } = "";
    public string? Name { get; set; }
    public string OwnerId { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public ETag MetaETag { get; set; }
    public bool Exists => MetaETag != default;
    public Dictionary<string, HouseholdMember> Members { get; } = [];
    public HashSet<string> ListIds { get; } = [];
}

public sealed record HouseholdMember(string UserId, string Role, string DisplayName, DateTimeOffset JoinedAt);

public interface IHouseholdRepository
{
    Task<HouseholdPartition> LoadAsync(string householdId, CancellationToken ct);
    Task<HouseholdMember?> GetMemberAsync(string householdId, string userId, CancellationToken ct);
    Task CreateAsync(string householdId, string name, HouseholdMember owner, CancellationToken ct);
    Task UpdateMetaAsync(HouseholdPartition household, CancellationToken ct);
    Task UpsertMemberAsync(string householdId, HouseholdMember member, CancellationToken ct);
    Task RemoveMemberAsync(string householdId, string userId, CancellationToken ct);
    Task AddListAsync(string householdId, string listId, CancellationToken ct);
    Task RemoveListAsync(string householdId, string listId, CancellationToken ct);
    Task DeleteAsync(HouseholdPartition household, CancellationToken ct);
}

public sealed class HouseholdRepository(TableStore store) : IHouseholdRepository
{
    private TableClient Table => store[Tables.Households];

    public async Task<HouseholdPartition> LoadAsync(string householdId, CancellationToken ct)
    {
        var h = new HouseholdPartition { HouseholdId = householdId };
        await foreach (var e in Table.QueryAsync<TableEntity>($"PartitionKey eq {Keys.Q(householdId)}", cancellationToken: ct))
        {
            if (e.RowKey == Keys.Meta)
            {
                h.Name = e.GetString("Name");
                h.OwnerId = e.GetString("OwnerId") ?? "";
                h.CreatedAt = e.GetDateTimeOffset("CreatedAt") ?? DateTimeOffset.MinValue;
                h.MetaETag = e.ETag;
            }
            else if (e.RowKey.StartsWith(Keys.MemberPrefix, StringComparison.Ordinal)) { var m = ToMember(e); h.Members[m.UserId] = m; }
            else if (e.RowKey.StartsWith(Keys.ListPrefix, StringComparison.Ordinal)) h.ListIds.Add(e.RowKey[Keys.ListPrefix.Length..]);
        }
        return h;
    }

    public async Task<HouseholdMember?> GetMemberAsync(string householdId, string userId, CancellationToken ct)
    {
        var r = await Table.GetEntityIfExistsAsync<TableEntity>(householdId, Keys.Member(userId), cancellationToken: ct);
        return r.HasValue ? ToMember(r.Value!) : null;
    }

    private static HouseholdMember ToMember(TableEntity e) => new(
        e.GetString("UserId") ?? e.RowKey[Keys.MemberPrefix.Length..], e.GetString("Role") ?? "member", e.GetString("DisplayName") ?? "",
        e.GetDateTimeOffset("JoinedAt") ?? DateTimeOffset.MinValue);

    private static TableEntity ToTable(string householdId, HouseholdMember m) => new(householdId, Keys.Member(m.UserId))
    {
        ["Kind"] = "member", ["UserId"] = m.UserId, ["Role"] = m.Role, ["DisplayName"] = m.DisplayName, ["JoinedAt"] = m.JoinedAt, ["SchemaVersion"] = 1,
    };

    public async Task CreateAsync(string householdId, string name, HouseholdMember owner, CancellationToken ct)
    {
        var meta = new TableEntity(householdId, Keys.Meta) { ["Kind"] = "meta", ["Name"] = name, ["OwnerId"] = owner.UserId, ["CreatedAt"] = DateTimeOffset.UtcNow, ["SchemaVersion"] = 1 };
        // Atomic: household and its owner membership are created together.
        await Table.SubmitTransactionAsync([new(TableTransactionActionType.Add, meta), new(TableTransactionActionType.Add, ToTable(householdId, owner))], ct);
    }

    public async Task UpdateMetaAsync(HouseholdPartition h, CancellationToken ct)
    {
        var meta = new TableEntity(h.HouseholdId, Keys.Meta) { ["Name"] = h.Name, ["OwnerId"] = h.OwnerId };
        try
        {
            await Table.UpdateEntityAsync(meta, h.MetaETag, TableUpdateMode.Merge, ct);
        }
        catch (RequestFailedException ex) when (ex.Status == 412)
        {
            throw new ConcurrencyException("Household changed concurrently.");
        }
    }

    public Task UpsertMemberAsync(string householdId, HouseholdMember member, CancellationToken ct) =>
        Table.UpsertEntityAsync(ToTable(householdId, member), TableUpdateMode.Replace, ct);

    public async Task RemoveMemberAsync(string householdId, string userId, CancellationToken ct) =>
        await Table.DeleteEntityAsync(householdId, Keys.Member(userId), ETag.All, ct);

    public Task AddListAsync(string householdId, string listId, CancellationToken ct) =>
        Table.UpsertEntityAsync(new TableEntity(householdId, Keys.List(listId)) { ["Kind"] = "list", ["ListId"] = listId }, TableUpdateMode.Replace, ct);

    public async Task RemoveListAsync(string householdId, string listId, CancellationToken ct) =>
        await Table.DeleteEntityAsync(householdId, Keys.List(listId), ETag.All, ct);

    public async Task DeleteAsync(HouseholdPartition h, CancellationToken ct)
    {
        var rows = new List<string> { Keys.Meta };
        rows.AddRange(h.Members.Keys.Select(Keys.Member));
        rows.AddRange(h.ListIds.Select(Keys.List));
        foreach (var rk in rows) await Table.DeleteEntityAsync(h.HouseholdId, rk, ETag.All, ct);
    }
}
