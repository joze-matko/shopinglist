using Azure;
using Azure.Data.Tables;

namespace ShoppingList.Api.Storage;

public interface IProductHistoryRepository
{
    /// <summary>Whole scope partition (bounded by the productHistorySize limit, normally one page).</summary>
    Task<List<ProductHistoryEntity>> ListAsync(string scope, CancellationToken ct);
    /// <summary>Applies upserts/deletes in entity group transactions with ETag checks. Throws <see cref="ConcurrencyException"/>.</summary>
    Task SaveAsync(string scope, IReadOnlyList<ProductHistoryEntity> upserts, IReadOnlyList<ProductHistoryEntity> deletes, CancellationToken ct);
    Task DeleteScopeAsync(string scope, CancellationToken ct);
}

public sealed class ProductHistoryRepository(TableStore store) : IProductHistoryRepository
{
    private TableClient Table => store[Tables.ProductHistory];

    public async Task<List<ProductHistoryEntity>> ListAsync(string scope, CancellationToken ct)
    {
        var list = new List<ProductHistoryEntity>();
        await foreach (var e in Table.QueryAsync<ProductHistoryEntity>(x => x.PartitionKey == scope, cancellationToken: ct)) list.Add(e);
        return list;
    }

    public async Task SaveAsync(string scope, IReadOnlyList<ProductHistoryEntity> upserts, IReadOnlyList<ProductHistoryEntity> deletes, CancellationToken ct)
    {
        var actions = new List<TableTransactionAction>();
        foreach (var e in upserts)
        {
            e.PartitionKey = scope;
            actions.Add(e.ETag == default
                ? new TableTransactionAction(TableTransactionActionType.Add, e)
                : new TableTransactionAction(TableTransactionActionType.UpdateReplace, e, e.ETag));
        }
        foreach (var e in deletes) actions.Add(new TableTransactionAction(TableTransactionActionType.Delete, e, e.ETag));
        foreach (var chunk in actions.Chunk(100))
        {
            try
            {
                await Table.SubmitTransactionAsync(chunk, ct);
            }
            catch (TableTransactionFailedException ex) when (ex.Status is 409 or 412 or 404)
            {
                throw new ConcurrencyException("Product history changed concurrently.");
            }
        }
    }

    public async Task DeleteScopeAsync(string scope, CancellationToken ct)
    {
        foreach (var e in await ListAsync(scope, ct)) await Table.DeleteEntityAsync(scope, e.RowKey, ETag.All, ct);
    }
}

public interface ITripRepository
{
    /// <summary>Idempotent (deterministic keys): retries overwrite the same row.</summary>
    Task UpsertAsync(ShoppingTripEntity trip, CancellationToken ct);
    Task<(List<ShoppingTripEntity> Items, string? Continuation)> ListAsync(string listId, int year, string? continuation, int pageSize, CancellationToken ct);
    Task DeleteOlderThanAsync(string listId, DateTimeOffset cutoff, CancellationToken ct);
}

public sealed class TripRepository(TableStore store) : ITripRepository
{
    private TableClient Table => store[Tables.ShoppingHistory];

    public Task UpsertAsync(ShoppingTripEntity trip, CancellationToken ct) => Table.UpsertEntityAsync(trip, TableUpdateMode.Replace, ct);

    public async Task<(List<ShoppingTripEntity> Items, string? Continuation)> ListAsync(string listId, int year, string? continuation, int pageSize, CancellationToken ct)
    {
        var pk = $"{listId}:{year:D4}";
        await foreach (var page in Table.QueryAsync<ShoppingTripEntity>(x => x.PartitionKey == pk, maxPerPage: pageSize, cancellationToken: ct).AsPages(continuation, pageSize))
            return (page.Values.ToList(), page.ContinuationToken);
        return ([], null);
    }

    public async Task DeleteOlderThanAsync(string listId, DateTimeOffset cutoff, CancellationToken ct)
    {
        // One bounded partition per year (first trips possible in 2026); rows older than the cutoff are removed.
        var lastYear = Math.Min(cutoff.UtcDateTime.Year, DateTime.UtcNow.Year + 1);
        for (var year = 2026; year <= lastYear; year++)
        {
            var pk = $"{listId}:{year:D4}";
            await foreach (var e in Table.QueryAsync<TableEntity>($"PartitionKey eq {Keys.Q(pk)} and CompletedAt lt datetime'{cutoff.UtcDateTime:yyyy-MM-ddTHH:mm:ssZ}'", select: ["PartitionKey", "RowKey"], cancellationToken: ct))
                await Table.DeleteEntityAsync(e.PartitionKey, e.RowKey, ETag.All, ct);
        }
    }
}
