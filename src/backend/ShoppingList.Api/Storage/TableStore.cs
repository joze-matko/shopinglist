using Azure.Core;
using Azure.Data.Tables;
using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Queues;
using Microsoft.Extensions.Options;
using ShoppingList.Api.Infrastructure;

namespace ShoppingList.Api.Storage;

public static class Tables
{
    public const string Users = "Users";
    public const string UserIdentities = "UserIdentities";
    public const string Sessions = "Sessions";
    public const string UserLists = "UserLists";
    public const string Households = "Households";
    public const string UserHouseholds = "UserHouseholds";
    public const string ShoppingLists = "ShoppingLists";
    public const string ProductHistory = "ProductHistory";
    public const string ShoppingHistory = "ShoppingHistory";
    public const string PushSubscriptions = "PushSubscriptions";
    public const string Invitations = "Invitations";
    public const string AllowedUsers = "AllowedUsers";
    public const string Configuration = "Configuration";
    public const string UserPreferences = "UserPreferences";
    public const string NotificationPreferences = "NotificationPreferences";
    public const string Maintenance = "Maintenance";

    public static readonly string[] All =
    [
        Users, UserIdentities, Sessions, UserLists, Households, UserHouseholds, ShoppingLists, ProductHistory, ShoppingHistory,
        PushSubscriptions, Invitations, AllowedUsers, Configuration, UserPreferences, NotificationPreferences, Maintenance,
    ];

    public const string NotificationQueue = "notifications";
    public const string BackupContainer = "backups";
}

/// <summary>
/// Singleton access to storage clients (clients are thread-safe and reused for connection pooling).
/// Uses a connection string locally (Azurite) and managed identity (DefaultAzureCredential) in Azure.
/// </summary>
public sealed class TableStore
{
    private readonly TableServiceClient _service;
    private readonly Dictionary<string, TableClient> _tables;

    public QueueServiceClient Queues { get; }
    public BlobServiceClient Blobs { get; }
    public bool IsEmulator { get; }

    public TableStore(IOptions<StorageOptions> options)
    {
        var o = options.Value;
        var tableOptions = new TableClientOptions();
        tableOptions.Retry.MaxRetries = 3;
        tableOptions.Retry.Mode = RetryMode.Exponential;
        tableOptions.Retry.Delay = TimeSpan.FromMilliseconds(200);
        var queueOptions = new QueueClientOptions { MessageEncoding = QueueMessageEncoding.None };
        if (!string.IsNullOrWhiteSpace(o.ConnectionString))
        {
            IsEmulator = IsEmulatorConnection(o.ConnectionString);
            _service = new TableServiceClient(o.ConnectionString, tableOptions);
            Queues = new QueueServiceClient(o.ConnectionString, queueOptions);
            Blobs = new BlobServiceClient(o.ConnectionString);
        }
        else
        {
            if (string.IsNullOrWhiteSpace(o.AccountName)) throw new InvalidOperationException("Storage:ConnectionString or Storage:AccountName must be configured.");
            var credential = new DefaultAzureCredential();
            _service = new TableServiceClient(new Uri($"https://{o.AccountName}.table.core.windows.net"), credential, tableOptions);
            Queues = new QueueServiceClient(new Uri($"https://{o.AccountName}.queue.core.windows.net"), credential, queueOptions);
            Blobs = new BlobServiceClient(new Uri($"https://{o.AccountName}.blob.core.windows.net"), credential);
        }
        _tables = Tables.All.ToDictionary(t => t, t => _service.GetTableClient(t));
    }

    public static bool IsEmulatorConnection(string? connectionString) =>
        connectionString is not null && (connectionString.Contains("UseDevelopmentStorage=true", StringComparison.OrdinalIgnoreCase)
            || connectionString.Contains("127.0.0.1", StringComparison.Ordinal) || connectionString.Contains("localhost", StringComparison.OrdinalIgnoreCase)
            || connectionString.Contains("devstoreaccount1", StringComparison.Ordinal));

    public TableClient this[string table] => _tables[table];

    public QueueClient NotificationQueue => Queues.GetQueueClient(Tables.NotificationQueue);

    /// <summary>Creates tables, queues and containers if missing (idempotent; used by tools and local startup).</summary>
    public async Task EnsureCreatedAsync(CancellationToken ct = default)
    {
        foreach (var t in _tables.Values) await t.CreateIfNotExistsAsync(ct);
        await NotificationQueue.CreateIfNotExistsAsync(cancellationToken: ct);
        await Queues.GetQueueClient(Tables.NotificationQueue + "-poison").CreateIfNotExistsAsync(cancellationToken: ct);
        await Blobs.GetBlobContainerClient(Tables.BackupContainer).CreateIfNotExistsAsync(cancellationToken: ct);
    }

    public TableServiceClient Service => _service;
}
