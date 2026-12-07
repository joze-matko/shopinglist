using Microsoft.Extensions.Logging;
using ShoppingList.Api.Infrastructure;
using ShoppingList.Api.Storage;

namespace ShoppingList.Api.Notifications;

public sealed record NotificationMessage(string Kind, string? ListId, string? UserId, string? Title, string? Body, string? Url, string? Type);

/// <summary>Enqueues notification work. Failures never fail the user's mutation (best effort + outbox recovery).</summary>
public interface INotificationQueue
{
    Task EnqueueAsync(NotificationMessage message, TimeSpan delay, CancellationToken ct);
}

public sealed class StorageNotificationQueue(TableStore store, ILogger<StorageNotificationQueue> logger) : INotificationQueue
{
    public async Task EnqueueAsync(NotificationMessage message, TimeSpan delay, CancellationToken ct)
    {
        try
        {
            await store.NotificationQueue.SendMessageAsync(Json.Serialize(message), visibilityTimeout: delay, cancellationToken: ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The NOTIFY outbox row stays pending and is re-enqueued by a later change to the list.
            logger.LogWarning(ex, "Failed to enqueue notification ({Kind})", message.Kind);
        }
    }
}
