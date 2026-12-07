using Azure.Data.Tables;
using ShoppingList.Api.Storage;

namespace ShoppingList.Api.Application;

/// <summary>
/// Runs a read-modify-write against one list partition with optimistic concurrency: the META entity is
/// updated with its ETag inside every entity group transaction, so a concurrent writer causes a 412 and
/// the whole unit is retried on fresh state (bounded retries with jitter).
/// </summary>
public sealed class ListWriter(IShoppingListRepository lists)
{
    public const int MaxAttempts = 10;

    /// <param name="mutate">Returns the transaction actions (excluding META) or null to abort. META is appended automatically when changed.</param>
    public async Task<ListPartition?> ExecuteAsync(string listId, Func<ListPartition, List<TableTransactionAction>?> mutate, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            var p = await lists.LoadAsync(listId, ct);
            if (p.Meta is null) return null;
            var actions = mutate(p);
            if (actions is null) return p;
            actions.Insert(0, new TableTransactionAction(TableTransactionActionType.UpdateReplace, p.Meta.ToTable(), p.Meta.ETag));
            try
            {
                await lists.SubmitAsync(actions, ct);
                return p;
            }
            catch (ConcurrencyException) when (attempt < MaxAttempts)
            {
                await Backoff(attempt, ct);
            }
        }
    }

    public static Task Backoff(int attempt, CancellationToken ct) =>
        Task.Delay(TimeSpan.FromMilliseconds(Math.Min(2000, Random.Shared.Next(20, 80) * Math.Pow(2, attempt - 1))), ct);
}
