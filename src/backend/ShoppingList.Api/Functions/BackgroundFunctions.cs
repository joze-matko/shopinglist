using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ShoppingList.Api.Application;
using ShoppingList.Api.Infrastructure;
using ShoppingList.Api.Notifications;

namespace ShoppingList.Api.Functions;

public sealed class BackgroundFunctions(NotificationService notifications, MaintenanceService maintenance, BackupService backups, IOptions<BackupOptions> backupOptions, ILogger<BackgroundFunctions> logger)
{
    /// <summary>Notification work. Failures are retried by the queue (maxDequeueCount 5, then poison queue).</summary>
    [Function("ProcessNotification")]
    public async Task ProcessNotification([QueueTrigger("notifications")] string message, CancellationToken ct)
    {
        NotificationMessage? msg;
        try
        {
            msg = Json.Deserialize<NotificationMessage>(message);
        }
        catch (System.Text.Json.JsonException)
        {
            logger.LogWarning("Discarding malformed notification message");
            return;
        }
        if (msg is not null) await notifications.ProcessAsync(msg, ct);
    }

    /// <summary>Daily retention/cleanup (03:15 UTC).</summary>
    [Function("Maintenance")]
    public Task Maintenance([TimerTrigger("0 15 3 * * *")] TimerInfo timer, CancellationToken ct) => maintenance.RunAsync(ct);

    /// <summary>Weekly logical backup (Sunday 02:30 UTC), only when Backup:Enabled.</summary>
    [Function("Backup")]
    public async Task Backup([TimerTrigger("0 30 2 * * 0")] TimerInfo timer, CancellationToken ct)
    {
        if (!backupOptions.Value.Enabled) return;
        await backups.BackupAsync(ct);
    }
}
