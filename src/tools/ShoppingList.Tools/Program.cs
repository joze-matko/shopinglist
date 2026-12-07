using System.Security.Cryptography;
using System.Text.Json;
using Azure.Data.Tables;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ShoppingList.Api;
using ShoppingList.Api.Application;
using ShoppingList.Api.Contracts;
using ShoppingList.Api.Infrastructure;
using ShoppingList.Api.Storage;

// Operational tools. Storage target: STORAGE_CONNECTION_STRING, or STORAGE_ACCOUNT_NAME (+ Azure login via
// DefaultAzureCredential), defaulting to the local emulator. Destructive commands refuse to run against
// anything but the emulator unless --i-know-this-is-production is passed.
var command = args.FirstOrDefault() ?? "help";
var connection = Environment.GetEnvironmentVariable("STORAGE_CONNECTION_STRING");
var account = Environment.GetEnvironmentVariable("STORAGE_ACCOUNT_NAME");
if (string.IsNullOrEmpty(connection) && string.IsNullOrEmpty(account)) connection = "UseDevelopmentStorage=true";
var isEmulator = TableStore.IsEmulatorConnection(connection);
var force = args.Contains("--i-know-this-is-production");

var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
{
    ["Storage:ConnectionString"] = connection,
    ["Storage:AccountName"] = account,
    ["Auth:SigningKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)), // tools never issue tokens
    ["Push:Mode"] = "Disabled",
}).Build();
await using var services = new ServiceCollection().AddLogging().AddShoppingListServices(config, "Tools").BuildServiceProvider();
var store = services.GetRequiredService<TableStore>();
T Get<T>() where T : notnull => services.GetRequiredService<T>();

void RequireSafeTarget(string what)
{
    if (isEmulator || force) return;
    Console.Error.WriteLine($"Refusing to {what} a non-emulator storage account without --i-know-this-is-production.");
    Environment.Exit(2);
}

switch (command)
{
    case "init":
        await store.EnsureCreatedAsync();
        if (await Get<IConfigurationRepository>().GetAsync("RegistrationMode", default) is null)
            await Get<AppConfigService>().UpdateAsync(RegistrationMode.Allowlist, null, "tools:init", default);
        Console.WriteLine($"Tables, queues and containers ready ({(isEmulator ? "emulator" : "Azure")}).");
        break;

    case "seed":
        RequireSafeTarget("seed");
        await store.EnsureCreatedAsync();
        await SeedAsync();
        break;

    case "reset":
        RequireSafeTarget("reset");
        foreach (var t in Tables.All) await store.Service.DeleteTableAsync(t);
        await store.NotificationQueue.DeleteIfExistsAsync();
        Console.WriteLine("All tables deleted. Table deletion is asynchronous in Azure; wait ~40 s before `init` there.");
        if (isEmulator) await store.EnsureCreatedAsync();
        break;

    case "allow":
        var email = args.ElementAtOrDefault(1) ?? throw new ArgumentException("Usage: allow <email>");
        await store.EnsureCreatedAsync();
        await Get<IConfigurationRepository>().UpsertAllowedAsync(new AllowedUserEntity
        {
            PartitionKey = Keys.AllowlistPartition, RowKey = Hashing.EmailHash(email), Email = Hashing.NormalizeEmail(email), AddedAt = DateTimeOffset.UtcNow, AddedBy = "tools",
        }, default);
        Console.WriteLine($"Allowlisted {Hashing.NormalizeEmail(email)}.");
        break;

    case "backup":
        Console.WriteLine($"Backup created: {await Get<BackupService>().BackupAsync(default)}");
        break;

    case "backups":
        foreach (var b in await Get<BackupService>().ListAsync(default)) Console.WriteLine(b);
        break;

    case "restore":
        RequireSafeTarget("restore into");
        var name = args.ElementAtOrDefault(1) is { } n && !n.StartsWith("--", StringComparison.Ordinal) ? n : (await Get<BackupService>().ListAsync(default)).FirstOrDefault()
            ?? throw new InvalidOperationException("No backups found.");
        Console.WriteLine($"Restored {await Get<BackupService>().RestoreAsync(name, default)} entities from {name}.");
        break;

    case "maintenance":
        Console.WriteLine($"Completed {await Get<MaintenanceService>().RunAsync(default)} maintenance tasks.");
        break;

    default:
        Console.WriteLine("""
            ShoppingList.Tools <command>
              init                 create tables/queues/containers; default registration mode Allowlist
              seed                 demo users, a household and lists (emulator only)
              reset                delete all tables (emulator only)
              allow <email>        add an email to the registration allowlist
              backup | backups     create a backup / list backups
              restore [name]       restore a backup (default: latest)
              maintenance          run retention cleanup now
            Target: STORAGE_CONNECTION_STRING or STORAGE_ACCOUNT_NAME (default: local emulator).
            """);
        break;
}

async Task SeedAsync()
{
    // Dev-auth identities so the seeded users can sign in through the development login form.
    var auth = Get<ShoppingList.Api.Auth.AuthService>();
    await Get<AppConfigService>().UpdateAsync(RegistrationMode.Public, null, "tools:seed", default);
    var ana = await auth.SignInAsync(new("dev", "ana@example.com", "ana@example.com", true, "Ana"), null, default);
    var bor = await auth.SignInAsync(new("dev", "bor@example.com", "bor@example.com", true, "Bor"), null, default);
    var anaUser = new CurrentUser(ana.UserId, "seed", ana.DisplayName, ana.Email, ana.EmailHash, true);
    var borUser = new CurrentUser(bor.UserId, "seed", bor.DisplayName, bor.Email, bor.EmailHash, false);

    var household = await Get<HouseholdService>().CreateAsync(anaUser, "Doma", default);
    var sharing = Get<SharingService>();
    var hInv = await sharing.CreateHouseholdInvitationAsync(anaUser, household.Id, null, default);
    await sharing.AcceptAsync(borUser, new InvitationRefRequest(hInv.Token, null), default);

    var sync = Get<SyncService>();
    var weekly = Guid.NewGuid().ToString("N");
    var party = Guid.NewGuid().ToString("N");
    OperationDto Op(string type, string listId, string entityId, object payload) =>
        new(Guid.NewGuid().ToString("N"), listId, type, entityId, 0, DateTimeOffset.UtcNow, JsonSerializer.SerializeToElement(payload, Json.Options));
    var items = new (string Name, long Qty, string Unit, string Cat)[]
    {
        ("Mleko", 2000, "l", "dairy"), ("Kruh", 1000, "pcs", "bakery"), ("Jabolka", 1500, "kg", "produce"), ("Jajca", 10000, "pcs", "dairy"),
        ("Testenine", 2000, "pack", "pantry"), ("Paradižnik", 1000, "kg", "produce"), ("Toaletni papir", 1000, "pack", "household"),
    };
    var ops = new List<OperationDto>
    {
        Op("list.create", weekly, weekly, new { name = "Tedenski nakup", colour = "#16a34a", icon = "shopping-cart", householdId = household.Id }),
        Op("list.create", party, party, new { name = "Zabava", colour = "#9333ea", icon = "party-popper" }),
    };
    ops.AddRange(items.Select(i => Op("item.create", weekly, Guid.NewGuid().ToString("N"), new { name = i.Name, quantityMilli = i.Qty, unit = i.Unit, categoryId = i.Cat })));
    ops.Add(Op("item.create", party, Guid.NewGuid().ToString("N"), new { name = "Čips", quantityMilli = 3000, unit = "pack", categoryId = "pantry" }));
    await sync.SyncAsync(anaUser, new SyncRequestDto("seed", ops, [], false), default);
    var inv = await sharing.CreateListInvitationAsync(anaUser, party, Roles.Viewer, null, default);
    await sharing.AcceptAsync(borUser, new InvitationRefRequest(inv.Token, null), default);
    await Get<AppConfigService>().UpdateAsync(RegistrationMode.Allowlist, null, "tools:seed", default);
    Console.WriteLine("Seeded users ana@example.com (admin if bootstrap-listed) and bor@example.com — sign in with the development login.");
}
