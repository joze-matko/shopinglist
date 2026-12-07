using System.Security.Cryptography;
using System.Text.Json;
using Azure.Data.Tables;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ShoppingList.Api;
using ShoppingList.Api.Application;
using ShoppingList.Api.Contracts;
using ShoppingList.Api.Infrastructure;
using ShoppingList.Api.Notifications;
using ShoppingList.Api.Storage;

namespace ShoppingList.Api.Tests;

/// <summary>
/// Integration test host over Azurite (start it with `npm run azurite` or the test script).
/// Tables are shared; every test uses fresh random ids so tests do not interfere.
/// </summary>
public sealed class TestHost : IAsyncLifetime
{
    public const string Emulator = "UseDevelopmentStorage=true";
    public ServiceProvider Services { get; private set; } = null!;

    public static Dictionary<string, string?> BaseSettings() => new()
    {
        ["Storage:ConnectionString"] = Emulator,
        ["Auth:SigningKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
        ["Auth:CookieSameSite"] = "Lax",
        ["Auth:CookieSecure"] = "false",
        ["Admin:BootstrapEmails"] = "bootstrap-admin@example.test",
        ["Push:Mode"] = "Mock",
        ["Push:AggregationSeconds"] = "5",
        ["Cors:AllowedOrigins"] = "http://localhost:5173",
    };

    public async Task InitializeAsync()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(BaseSettings()).Build();
        Services = new ServiceCollection().AddLogging().AddShoppingListServices(config, "Test").BuildServiceProvider();
        var store = Services.GetRequiredService<TableStore>();
        await store.EnsureCreatedAsync();
        // Clean global configuration so registration tests start from defaults.
        foreach (var t in new[] { Tables.Configuration, Tables.AllowedUsers })
            await foreach (var e in store[t].QueryAsync<TableEntity>(select: ["PartitionKey", "RowKey"]))
                await store[t].DeleteEntityAsync(e.PartitionKey, e.RowKey);
        await store.NotificationQueue.ClearMessagesAsync();
        await Get<AppConfigService>().UpdateAsync(RegistrationMode.Public, new Dictionary<string, int> { ["maxUsers"] = 100_000 }, "tests", default);
    }

    public Task DisposeAsync() => Services.DisposeAsync().AsTask();

    public T Get<T>() where T : notnull => Services.GetRequiredService<T>();

    public static string Id() => Guid.NewGuid().ToString("N");

    /// <summary>Creates an active user directly in storage.</summary>
    public async Task<CurrentUser> CreateUserAsync(string name = "User", bool admin = false)
    {
        var id = Id();
        var email = $"{id[..8]}@example.test";
        await Get<IUserRepository>().AddAsync(new UserEntity
        {
            UserId = id, DisplayName = name, Email = email, EmailHash = Hashing.EmailHash(email), EmailVerified = true,
            Role = admin ? "SystemAdmin" : "User", Status = "Active", RegistrationDate = DateTimeOffset.UtcNow,
        }, default);
        return new CurrentUser(id, "s1", name, email, Hashing.EmailHash(email), admin);
    }

    // ---------------------------------------------------------------- sync helpers

    public static OperationDto Op(string type, string listId, string entityId, object payload, DateTimeOffset? at = null) =>
        new(Id(), listId, type, entityId, 0, at ?? DateTimeOffset.UtcNow, JsonSerializer.SerializeToElement(payload, Json.Options));

    public Task<SyncResponseDto> SyncAsync(CurrentUser user, params OperationDto[] ops) =>
        Get<SyncService>().SyncAsync(user, new SyncRequestDto("device1", [.. ops], [], false), default);

    public Task<SyncResponseDto> PullAsync(CurrentUser user, string listId, long since) =>
        Get<SyncService>().SyncAsync(user, new SyncRequestDto("device1", [], [new KnownListDto(listId, since)], false), default);

    public async Task<string> CreateListAsync(CurrentUser user, string name = "Groceries", string? householdId = null)
    {
        var listId = Id();
        var r = await SyncAsync(user, Op("list.create", listId, listId, new { name, colour = "#16a34a", icon = "shopping-cart", currency = "EUR", householdId }));
        Assert.Equal(OpStatus.Applied, r.Results.Single().Status);
        return listId;
    }

    public static OperationDto AddItem(string listId, string name, string? itemId = null, object? extra = null) =>
        Op("item.create", listId, itemId ?? Id(), extra ?? new { name, quantityMilli = 1000, unit = "pcs", categoryId = "other" });

    /// <summary>Adds a direct member through an invitation (the real flow).</summary>
    public async Task ShareAsync(CurrentUser owner, string listId, CurrentUser member, string role = Roles.Editor)
    {
        var sharing = Get<SharingService>();
        var inv = await sharing.CreateListInvitationAsync(owner, listId, role, null, default);
        await sharing.AcceptAsync(member, new InvitationRefRequest(inv.Token, null), default);
    }

    public static HttpRequest Request(string? bearer = null, string method = "GET")
    {
        var ctx = new DefaultHttpContext();
        ctx.Request.Method = method;
        if (bearer is not null) ctx.Request.Headers.Authorization = "Bearer " + bearer;
        return ctx.Request;
    }

    public MockPushSender Push => Get<MockPushSender>();
}

[CollectionDefinition(Name)]
public sealed class StorageCollection : ICollectionFixture<TestHost>
{
    public const string Name = "storage";
}
