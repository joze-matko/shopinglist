using Azure;
using Azure.Data.Tables;

namespace ShoppingList.Api.Storage;

public interface IPushSubscriptionRepository
{
    Task<List<PushSubscriptionEntity>> ListAsync(string userId, CancellationToken ct);
    Task UpsertAsync(PushSubscriptionEntity subscription, CancellationToken ct);
    Task DeleteAsync(string userId, string deviceId, CancellationToken ct);
    Task MarkDeliveredAsync(string userId, string deviceId, DateTimeOffset at, CancellationToken ct);
}

public sealed class PushSubscriptionRepository(TableStore store) : IPushSubscriptionRepository
{
    private TableClient Table => store[Tables.PushSubscriptions];

    public async Task<List<PushSubscriptionEntity>> ListAsync(string userId, CancellationToken ct)
    {
        var list = new List<PushSubscriptionEntity>();
        await foreach (var e in Table.QueryAsync<PushSubscriptionEntity>(x => x.PartitionKey == userId, cancellationToken: ct)) list.Add(e);
        return list;
    }

    public Task UpsertAsync(PushSubscriptionEntity s, CancellationToken ct) => Table.UpsertEntityAsync(s, TableUpdateMode.Replace, ct);

    public async Task DeleteAsync(string userId, string deviceId, CancellationToken ct) => await Table.DeleteEntityAsync(userId, deviceId, ETag.All, ct);

    public async Task MarkDeliveredAsync(string userId, string deviceId, DateTimeOffset at, CancellationToken ct)
    {
        try
        {
            await Table.UpdateEntityAsync(new TableEntity(userId, deviceId) { ["LastSuccessfulDeliveryAt"] = at }, ETag.All, TableUpdateMode.Merge, ct);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            // Subscription removed concurrently.
        }
    }
}
