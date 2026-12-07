using Azure;
using Azure.Data.Tables;

namespace ShoppingList.Api.Storage;

/// <summary>Raised when an optimistic-concurrency precondition (ETag) fails; callers retry with fresh state.</summary>
public sealed class ConcurrencyException(string message) : Exception(message);

public interface IShoppingListRepository
{
    /// <summary>Loads META, items, members and the outbox in one partition query (OP records excluded).</summary>
    Task<ListPartition> LoadAsync(string listId, CancellationToken ct);

    /// <summary>Authorization lookup: META + the caller's MEMBER row in a single request.</summary>
    Task<(ListMeta? Meta, ListMember? Member)> LoadAccessAsync(string listId, string userId, CancellationToken ct);

    /// <summary>Items and members changed after <paramref name="sinceVersion"/> (all when 0), plus all members.</summary>
    Task<(List<ListItem> Items, List<ListMember> Members)> LoadChangesAsync(string listId, long sinceVersion, CancellationToken ct);

    Task<Dictionary<string, OpRecord>> GetOpRecordsAsync(string listId, IReadOnlyCollection<string> opIds, CancellationToken ct);

    /// <summary>Submits an entity group transaction (≤ 100 entities, same partition). Throws <see cref="ConcurrencyException"/> on ETag/insert conflicts.</summary>
    Task SubmitAsync(IReadOnlyList<TableTransactionAction> actions, CancellationToken ct);

    Task<List<TableEntity>> QueryAsync(string listId, string filterSuffix, IEnumerable<string>? select, CancellationToken ct);
    Task DeleteEntitiesAsync(string listId, IEnumerable<string> rowKeys, CancellationToken ct);
}

public sealed class ShoppingListRepository(TableStore store) : IShoppingListRepository
{
    private TableClient Table => store[Tables.ShoppingLists];

    public async Task<ListPartition> LoadAsync(string listId, CancellationToken ct)
    {
        var p = new ListPartition();
        var filter = $"PartitionKey eq {Keys.Q(listId)} and RowKey lt {Keys.Q(Keys.OpPrefix)}";
        await foreach (var e in Table.QueryAsync<TableEntity>(filter, cancellationToken: ct))
        {
            if (e.RowKey == Keys.Meta) p.Meta = ListMeta.From(e);
            else if (e.RowKey == Keys.Notify) p.Notify = NotifyOutbox.From(e);
            else if (e.RowKey.StartsWith(Keys.ItemPrefix, StringComparison.Ordinal)) { var i = ListItem.From(e); p.Items[i.ItemId] = i; }
            else if (e.RowKey.StartsWith(Keys.MemberPrefix, StringComparison.Ordinal)) { var m = ListMember.From(e); p.Members[m.UserId] = m; }
        }
        return p;
    }

    public async Task<(ListMeta? Meta, ListMember? Member)> LoadAccessAsync(string listId, string userId, CancellationToken ct)
    {
        ListMeta? meta = null;
        ListMember? member = null;
        var filter = $"PartitionKey eq {Keys.Q(listId)} and (RowKey eq {Keys.Q(Keys.Meta)} or RowKey eq {Keys.Q(Keys.Member(userId))})";
        await foreach (var e in Table.QueryAsync<TableEntity>(filter, cancellationToken: ct))
        {
            if (e.RowKey == Keys.Meta) meta = ListMeta.From(e);
            else member = ListMember.From(e);
        }
        return (meta, member);
    }

    public async Task<(List<ListItem> Items, List<ListMember> Members)> LoadChangesAsync(string listId, long sinceVersion, CancellationToken ct)
    {
        var items = new List<ListItem>();
        var members = new List<ListMember>();
        // One request: item range filtered by version, plus every member row (members are few).
        var filter = $"PartitionKey eq {Keys.Q(listId)} and RowKey ge {Keys.Q(Keys.ItemPrefix)} and RowKey lt {Keys.Q(Keys.PrefixEnd(Keys.MemberPrefix))}"
            + (sinceVersion > 0 ? $" and (Version gt {sinceVersion}L or RowKey ge {Keys.Q(Keys.MemberPrefix)})" : "");
        await foreach (var e in Table.QueryAsync<TableEntity>(filter, cancellationToken: ct))
        {
            if (e.RowKey.StartsWith(Keys.ItemPrefix, StringComparison.Ordinal))
            {
                var item = ListItem.From(e);
                if (sinceVersion == 0 && item.IsDeleted) continue; // full snapshots omit tombstones
                items.Add(item);
            }
            else members.Add(ListMember.From(e));
        }
        return (items, members);
    }

    public async Task<Dictionary<string, OpRecord>> GetOpRecordsAsync(string listId, IReadOnlyCollection<string> opIds, CancellationToken ct)
    {
        var result = new Dictionary<string, OpRecord>();
        // Azure Table Storage allows at most 15 discrete comparisons per filter: query in chunks.
        foreach (var chunk in opIds.Distinct().Chunk(12))
        {
            var keys = string.Join(" or ", chunk.Select(id => $"RowKey eq {Keys.Q(Keys.Op(id))}"));
            var filter = $"PartitionKey eq {Keys.Q(listId)} and ({keys})";
            await foreach (var e in Table.QueryAsync<TableEntity>(filter, cancellationToken: ct))
            {
                var r = OpRecord.From(e);
                result[r.OpId] = r;
            }
        }
        return result;
    }

    public async Task SubmitAsync(IReadOnlyList<TableTransactionAction> actions, CancellationToken ct)
    {
        if (actions.Count == 0) return;
        if (actions.Count > 100) throw new InvalidOperationException("Entity group transactions are limited to 100 operations.");
        try
        {
            await Table.SubmitTransactionAsync(actions, ct);
        }
        catch (TableTransactionFailedException ex) when (ex.Status is 412 or 409)
        {
            throw new ConcurrencyException($"Transaction conflict ({ex.Status}) at action {ex.FailedTransactionActionIndex}.");
        }
        catch (RequestFailedException ex) when (ex.Status is 412 or 409)
        {
            throw new ConcurrencyException($"Transaction conflict ({ex.Status}).");
        }
    }

    public async Task<List<TableEntity>> QueryAsync(string listId, string filterSuffix, IEnumerable<string>? select, CancellationToken ct)
    {
        var list = new List<TableEntity>();
        var filter = $"PartitionKey eq {Keys.Q(listId)}" + (string.IsNullOrEmpty(filterSuffix) ? "" : " and " + filterSuffix);
        await foreach (var e in Table.QueryAsync<TableEntity>(filter, select: select, cancellationToken: ct)) list.Add(e);
        return list;
    }

    public async Task DeleteEntitiesAsync(string listId, IEnumerable<string> rowKeys, CancellationToken ct)
    {
        foreach (var chunk in rowKeys.Chunk(100))
        {
            var actions = chunk.Select(rk => new TableTransactionAction(TableTransactionActionType.Delete, new TableEntity(listId, rk), ETag.All)).ToList();
            try
            {
                await Table.SubmitTransactionAsync(actions, ct);
            }
            catch (TableTransactionFailedException ex) when (ex.Status == 404)
            {
                // Some rows were already deleted (e.g. a concurrent cleanup): fall back to individual deletes.
                foreach (var rk in chunk) await Table.DeleteEntityAsync(listId, rk, ETag.All, ct);
            }
        }
    }
}
