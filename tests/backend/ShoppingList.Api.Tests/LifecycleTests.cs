using Azure.Data.Tables;
using ShoppingList.Api.Application;
using ShoppingList.Api.Auth;
using ShoppingList.Api.Contracts;
using ShoppingList.Api.Infrastructure;
using ShoppingList.Api.Notifications;
using ShoppingList.Api.Storage;
using static ShoppingList.Api.Tests.SecurityTests;

namespace ShoppingList.Api.Tests;

[Collection(StorageCollection.Name)]
public sealed class RegistrationTests(TestHost host)
{
    private static ExternalIdentity Identity(string? email = null) =>
        new("google", TestHost.Id(), email ?? $"{TestHost.Id()[..10]}@example.test", true, "New User");

    [Fact]
    public async Task Registration_modes_are_enforced()
    {
        var auth = host.Get<AuthService>();
        var config = host.Get<AppConfigService>();
        try
        {
            await config.UpdateAsync(RegistrationMode.Disabled, null, "t", default);
            await AssertApi(403, () => auth.SignInAsync(Identity(), null, default));

            await config.UpdateAsync(RegistrationMode.Allowlist, null, "t", default);
            var listed = Identity();
            await AssertApi(403, () => auth.SignInAsync(listed, null, default));
            var admin = await host.CreateUserAsync("Admin", admin: true);
            await host.Get<AdminService>().AddAllowlistAsync(admin, listed.Email.ToUpperInvariant(), default); // normalized
            var user = await auth.SignInAsync(listed, null, default);
            Assert.Equal("Active", user.Status);
            // Existing users keep signing in, same account for the same subject.
            Assert.Equal(user.UserId, (await auth.SignInAsync(listed, null, default)).UserId);

            await config.UpdateAsync(RegistrationMode.InvitationOnly, null, "t", default);
            await AssertApi(403, () => auth.SignInAsync(Identity(), null, default));
            var owner = await host.CreateUserAsync();
            var listId = await host.CreateListAsync(owner);
            var inv = await host.Get<SharingService>().CreateListInvitationAsync(owner, listId, Roles.Editor, null, default);
            Assert.Equal("Active", (await auth.SignInAsync(Identity(), inv.Token, default)).Status);

            // Bootstrap administrators can always register and become admins.
            await config.UpdateAsync(RegistrationMode.Disabled, null, "t", default);
            var boot = await auth.SignInAsync(Identity("Bootstrap-Admin@example.test"), null, default);
            Assert.Equal("SystemAdmin", boot.Role);

            // Unverified emails are refused.
            await config.UpdateAsync(RegistrationMode.Public, null, "t", default);
            await AssertApi(403, () => auth.SignInAsync(Identity() with { EmailVerified = false }, null, default));
        }
        finally
        {
            await config.UpdateAsync(RegistrationMode.Public, null, "t", default);
        }
    }

    [Fact]
    public async Task Max_users_limit_is_enforced()
    {
        var auth = host.Get<AuthService>();
        var config = host.Get<AppConfigService>();
        var current = await config.RegisteredUsersAsync(default);
        try
        {
            await config.UpdateAsync(RegistrationMode.Public, new Dictionary<string, int> { ["maxUsers"] = current + 1 }, "t", default);
            await auth.SignInAsync(Identity(), null, default);
            await AssertApi(403, () => auth.SignInAsync(Identity(), null, default));
        }
        finally
        {
            await config.UpdateAsync(RegistrationMode.Public, new Dictionary<string, int> { ["maxUsers"] = 100_000 }, "t", default);
        }
    }

    [Fact]
    public async Task Concurrent_first_sign_in_creates_one_account()
    {
        var auth = host.Get<AuthService>();
        var identity = Identity();
        var users = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => auth.SignInAsync(identity, null, default)));
        Assert.Single(users.Select(u => u.UserId).Distinct());
    }

    [Fact]
    public async Task Disabled_user_cannot_sign_in()
    {
        var auth = host.Get<AuthService>();
        var identity = Identity();
        var user = await auth.SignInAsync(identity, null, default);
        var admin = await host.CreateUserAsync("Admin", admin: true);
        await host.Get<AdminService>().UpdateUserAsync(admin, user.UserId, new AdminUserPatch("Disabled", null), default);
        await AssertApi(403, () => auth.SignInAsync(identity, null, default));
    }
}

[Collection(StorageCollection.Name)]
public sealed class NotificationTests(TestHost host)
{
    [Fact]
    public async Task Changes_are_aggregated_into_one_push_per_other_member()
    {
        var a = await host.CreateUserAsync("Ana");
        var b = await host.CreateUserAsync("Bor");
        var listId = await host.CreateListAsync(a, "Weekend");
        await host.ShareAsync(a, listId, b);
        await host.Get<PushSubscriptionService>().SubscribeAsync(a, new PushSubscribeRequest("dev-a", "https://fcm.googleapis.com/fcm/send/a", "p", "x", "web"), default);
        await host.Get<PushSubscriptionService>().SubscribeAsync(b, new PushSubscribeRequest("dev-b", "https://fcm.googleapis.com/fcm/send/b", "p", "x", "web"), default);

        await host.SyncAsync(a, TestHost.AddItem(listId, "Milk"));
        await host.SyncAsync(a, TestHost.AddItem(listId, "Bread"), TestHost.AddItem(listId, "Eggs"));

        // One outbox row for the list.
        var store = host.Get<TableStore>();
        var outbox = await store[Tables.ShoppingLists].GetEntityIfExistsAsync<TableEntity>(listId, Keys.Notify);
        Assert.True(outbox.HasValue);

        var before = host.Push.Sent.Count;
        var service = host.Get<NotificationService>();
        await service.ProcessAsync(new NotificationMessage("list", listId, null, null, null, null, null), default);
        await service.ProcessAsync(new NotificationMessage("list", listId, null, null, null, null, null), default); // duplicate message: no-op

        var sent = host.Push.Sent.Skip(before).Where(s => s.Payload.ListId == listId).ToList();
        var push = Assert.Single(sent);
        Assert.Equal(b.UserId, push.UserId);
        Assert.Contains("3", push.Payload.Body);
        Assert.DoesNotContain("Milk", push.Payload.Body); // no item contents in notifications
        Assert.False((await store[Tables.ShoppingLists].GetEntityIfExistsAsync<TableEntity>(listId, Keys.Notify)).HasValue);
    }

    [Fact]
    public async Task Muted_lists_and_private_lists_produce_no_notifications()
    {
        var a = await host.CreateUserAsync();
        var b = await host.CreateUserAsync();
        var privateList = await host.CreateListAsync(a);
        await host.SyncAsync(a, TestHost.AddItem(privateList, "x"));
        var store = host.Get<TableStore>();
        Assert.False((await store[Tables.ShoppingLists].GetEntityIfExistsAsync<TableEntity>(privateList, Keys.Notify)).HasValue);

        var shared = await host.CreateListAsync(a);
        await host.ShareAsync(a, shared, b);
        await host.Get<PushSubscriptionService>().SubscribeAsync(b, new PushSubscribeRequest("dev-b", "https://fcm.googleapis.com/fcm/send/b2", "p", "x", "web"), default);
        await host.Get<PreferencesService>().UpdateAsync(b, new PreferencesPatchDto(null, null, new NotificationSettingsDto(true, true, false, true, true, true, [shared])), default);
        await host.SyncAsync(a, TestHost.AddItem(shared, "y"));
        var before = host.Push.Sent.Count;
        await host.Get<NotificationService>().ProcessAsync(new NotificationMessage("list", shared, null, null, null, null, null), default);
        Assert.Equal(before, host.Push.Sent.Count);
    }
}

[Collection(StorageCollection.Name)]
public sealed class MaintenanceAndBackupTests(TestHost host)
{
    [Fact]
    public async Task Cleanup_purges_old_tombstones_and_raises_watermark()
    {
        var user = await host.CreateUserAsync();
        var listId = await host.CreateListAsync(user);
        var itemId = TestHost.Id();
        await host.SyncAsync(user, TestHost.AddItem(listId, "Gone soon", itemId));
        await host.SyncAsync(user, TestHost.Op("item.delete", listId, itemId, new { }));
        var v = (await host.PullAsync(user, listId, 0)).Lists.Single().Version;

        var config = host.Get<AppConfigService>();
        await config.UpdateAsync(null, new Dictionary<string, int> { ["changeRetentionDays"] = 0, ["idempotencyRetentionDays"] = 0 }, "t", default);
        try
        {
            await Task.Delay(1100);
            await host.Get<MaintenanceService>().CleanupListAsync(listId, default);
        }
        finally
        {
            await config.UpdateAsync(null, new Dictionary<string, int> { ["changeRetentionDays"] = 30, ["idempotencyRetentionDays"] = 30 }, "t", default);
        }
        var rows = await host.Get<IShoppingListRepository>().QueryAsync(listId, "", ["RowKey"], default);
        Assert.DoesNotContain(rows, r => r.RowKey == Keys.Item(itemId));
        Assert.DoesNotContain(rows, r => r.RowKey.StartsWith(Keys.OpPrefix, StringComparison.Ordinal));
        // A client that last synced before the purge gets a full snapshot.
        Assert.Equal(ChangeStatus.Full, (await host.PullAsync(user, listId, v - 1)).Lists.Single().Status);
    }

    [Fact]
    public async Task Deleted_list_is_purged_by_maintenance()
    {
        var user = await host.CreateUserAsync();
        var listId = await host.CreateListAsync(user);
        await host.SyncAsync(user, TestHost.AddItem(listId, "a"));
        Assert.Equal(OpStatus.Applied, (await host.SyncAsync(user, TestHost.Op("list.delete", listId, listId, new { }))).Results.Single().Status);
        Assert.Equal(ChangeStatus.Gone, (await host.PullAsync(user, listId, 1)).Lists.Single().Status);
        await host.Get<MaintenanceService>().PurgeListAsync(listId, default);
        Assert.Empty(await host.Get<IShoppingListRepository>().QueryAsync(listId, "", ["RowKey"], default));
    }

    [Fact]
    public async Task Backup_and_restore_round_trip()
    {
        var user = await host.CreateUserAsync();
        var listId = await host.CreateListAsync(user, "Backup me");
        await host.SyncAsync(user, TestHost.AddItem(listId, "Čokolada", extra: new { name = "Čokolada", quantityMilli = 2500, unit = "kg", estimatedPriceMinor = 399 }));

        var backups = host.Get<BackupService>();
        var before = (await host.PullAsync(user, listId, 0)).Lists.Single().Version;
        var name = await backups.BackupAsync(default, keep: 3);
        Assert.Contains(name, await backups.ListAsync(default));

        var repo = host.Get<IShoppingListRepository>();
        var rows = await repo.QueryAsync(listId, "", ["RowKey"], default);
        await repo.DeleteEntitiesAsync(listId, rows.Select(r => r.RowKey), default);
        Assert.Equal(ChangeStatus.Gone, (await host.PullAsync(user, listId, 0)).Lists.Single().Status);

        await backups.RestoreAsync(name, default, [Tables.ShoppingLists]);
        var restored = (await host.PullAsync(user, listId, 0)).Lists.Single();
        Assert.Equal("Backup me", restored.Meta!.Name);
        Assert.True(restored.Version > before + BackupService.RestoreVersionJump - 1);
        Assert.Equal(ChangeStatus.Full, (await host.PullAsync(user, listId, before)).Lists.Single().Status); // stale clients resync fully
        var item = Assert.Single(restored.Items!);
        Assert.Equal("Čokolada", item.Name);
        Assert.Equal(2500, item.QuantityMilli);
        Assert.Equal(399, item.EstimatedPriceMinor);
        // Writes keep working on restored data (ETags/versions intact).
        Assert.Equal(OpStatus.Applied, (await host.SyncAsync(user, TestHost.AddItem(listId, "after restore"))).Results.Single().Status);
    }

    [Fact]
    public void Backup_serialization_preserves_types()
    {
        var e = new TableEntity("p", "r")
        {
            ["S"] = "x", ["I"] = 5, ["L"] = long.MaxValue, ["D"] = 1.5, ["B"] = true, ["T"] = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero),
            ["G"] = Guid.Parse("11111111-2222-3333-4444-555555555555"), ["X"] = new byte[] { 1, 2, 3 }, ["N"] = null,
        };
        var back = BackupService.Deserialize(BackupService.Serialize(e));
        Assert.Equal("x", back["S"]);
        Assert.Equal(5, back["I"]);
        Assert.Equal(long.MaxValue, back["L"]);
        Assert.Equal(1.5, back["D"]);
        Assert.Equal(true, back["B"]);
        Assert.Equal(e["T"], back["T"]);
        Assert.Equal(e["G"], back["G"]);
        Assert.Equal(new byte[] { 1, 2, 3 }, (byte[])back["X"]);
    }
}

[Collection(StorageCollection.Name)]
public sealed class AccountTests(TestHost host)
{
    [Fact]
    public async Task Deleting_an_account_transfers_shared_lists_and_deletes_private_data()
    {
        var auth = host.Get<AuthService>();
        var identity = new ExternalIdentity("google", TestHost.Id(), $"{TestHost.Id()[..10]}@example.test", true, "Leaver");
        var entity = await auth.SignInAsync(identity, null, default);
        var leaver = new CurrentUser(entity.UserId, "s", entity.DisplayName, entity.Email, entity.EmailHash, false);
        var heir = await host.CreateUserAsync("Heir");

        var shared = await host.CreateListAsync(leaver, "Shared");
        await host.ShareAsync(leaver, shared, heir);
        var priv = await host.CreateListAsync(leaver, "Private");
        await host.SyncAsync(leaver, TestHost.AddItem(shared, "Kept item"));
        await host.Get<PreferencesService>().UpdateAsync(leaver, new PreferencesPatchDto("sl", null, null), default);

        var export = Json.Serialize(await host.Get<AccountService>().ExportAsync(leaver, default));
        Assert.Contains("Kept item", export);
        Assert.Contains(leaver.Email, export);

        await host.Get<AccountService>().DeleteAsync(leaver, default);

        var forHeir = (await host.PullAsync(heir, shared, 0)).Lists.Single();
        Assert.Equal(Roles.Owner, forHeir.Meta!.Role);
        Assert.Equal("Kept item", forHeir.Items!.Single().Name);
        Assert.DoesNotContain(forHeir.Members!, m => m.UserId == leaver.UserId);

        Assert.True((await host.Get<IShoppingListRepository>().LoadAccessAsync(priv, heir.UserId, default)).Meta!.IsDeleted);
        Assert.Null(await host.Get<IUserRepository>().GetAsync(leaver.UserId, default));
        Assert.Null(await host.Get<IUserIdentityRepository>().FindAsync(Keys.Identity("google", identity.Subject), default));
        Assert.Null(await host.Get<IUserPreferencesRepository>().GetAsync(leaver.UserId, default));

        // Signing in again creates a brand-new account.
        var again = await auth.SignInAsync(identity, null, default);
        Assert.NotEqual(leaver.UserId, again.UserId);
    }
}
