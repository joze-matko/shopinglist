using ShoppingList.Api.Application;
using ShoppingList.Api.Contracts;
using ShoppingList.Api.Storage;

namespace ShoppingList.Api.Tests;

[Collection(StorageCollection.Name)]
public sealed class SyncTests(TestHost host)
{
    [Fact]
    public async Task Create_list_and_items_then_delta_contains_only_new_changes()
    {
        var user = await host.CreateUserAsync();
        var listId = await host.CreateListAsync(user);
        var r1 = await host.SyncAsync(user, TestHost.AddItem(listId, "Milk"), TestHost.AddItem(listId, "Bread"));
        Assert.All(r1.Results, r => Assert.Equal(OpStatus.Applied, r.Status));

        var full = (await host.PullAsync(user, listId, 0)).Lists.Single();
        Assert.Equal(ChangeStatus.Full, full.Status);
        Assert.Equal(2, full.Items!.Count);
        Assert.Equal(Roles.Owner, full.Meta!.Role);

        var r2 = await host.SyncAsync(user, TestHost.AddItem(listId, "Eggs"));
        var delta = (await host.PullAsync(user, listId, full.Version)).Lists.Single();
        Assert.Equal(ChangeStatus.Delta, delta.Status);
        Assert.Equal("Eggs", Assert.Single(delta.Items!).Name);
        Assert.Equal(r2.Results.Single().Version, delta.Version);

        var unchanged = (await host.PullAsync(user, listId, delta.Version)).Lists.Single();
        Assert.Equal(ChangeStatus.Unchanged, unchanged.Status);
        Assert.Null(unchanged.Items);
    }

    [Fact]
    public async Task Retried_operation_is_applied_once()
    {
        var user = await host.CreateUserAsync();
        var listId = await host.CreateListAsync(user);
        var op = TestHost.AddItem(listId, "Apples");
        var first = await host.SyncAsync(user, op);
        var retry = await host.SyncAsync(user, op);
        Assert.Equal(OpStatus.Applied, first.Results.Single().Status);
        Assert.Equal(OpStatus.Duplicate, retry.Results.Single().Status);
        Assert.Equal(first.Results.Single().Version, retry.Results.Single().Version);

        var list = (await host.PullAsync(user, listId, 0)).Lists.Single();
        Assert.Single(list.Items!);
        Assert.Equal(first.Results.Single().Version, list.Version); // the retry did not bump the version

        // The same op twice in one request is also applied once.
        var op2 = TestHost.AddItem(listId, "Pears");
        var both = await host.SyncAsync(user, op2, op2);
        Assert.Single(both.Results);
    }

    [Fact]
    public async Task Retried_list_create_is_duplicate_not_conflict()
    {
        var user = await host.CreateUserAsync();
        var listId = TestHost.Id();
        var op = TestHost.Op("list.create", listId, listId, new { name = "A", colour = "#16a34a", icon = "shopping-cart" });
        Assert.Equal(OpStatus.Applied, (await host.SyncAsync(user, op)).Results.Single().Status);
        Assert.Equal(OpStatus.Duplicate, (await host.SyncAsync(user, op)).Results.Single().Status);
    }

    [Fact]
    public async Task Concurrent_writers_on_one_list_are_serialized_without_lost_updates()
    {
        var users = new List<CurrentUser>();
        var owner = await host.CreateUserAsync("Owner");
        var listId = await host.CreateListAsync(owner);
        for (var i = 0; i < 5; i++)
        {
            var u = await host.CreateUserAsync($"U{i}");
            await host.ShareAsync(owner, listId, u);
            users.Add(u);
        }
        var before = (await host.PullAsync(owner, listId, 0)).Lists.Single().Version;

        // 5 users × 4 requests × 2 items, all in parallel.
        var tasks = users.SelectMany(u => Enumerable.Range(0, 4).Select(_ =>
            host.SyncAsync(u, TestHost.AddItem(listId, "x"), TestHost.AddItem(listId, "y")))).ToList();
        var responses = await Task.WhenAll(tasks);

        Assert.All(responses.SelectMany(r => r.Results), r => Assert.Equal(OpStatus.Applied, r.Status));
        var list = (await host.PullAsync(owner, listId, 0)).Lists.Single();
        Assert.Equal(40, list.Items!.Count);
        // One version per committed transaction: every request got a distinct version.
        var versions = responses.Select(r => r.Results[0].Version!.Value).ToList();
        Assert.Equal(versions.Count, versions.Distinct().Count());
        Assert.Equal(before + 20, list.Version);
    }

    [Fact]
    public async Task Concurrent_updates_to_different_fields_are_merged()
    {
        var a = await host.CreateUserAsync("A");
        var b = await host.CreateUserAsync("B");
        var listId = await host.CreateListAsync(a);
        await host.ShareAsync(a, listId, b);
        var itemId = TestHost.Id();
        await host.SyncAsync(a, TestHost.AddItem(listId, "Cheese", itemId));

        await Task.WhenAll(
            host.SyncAsync(a, TestHost.Op("item.update", listId, itemId, new { quantityMilli = 3000 })),
            host.SyncAsync(b, TestHost.Op("item.update", listId, itemId, new { note = "Gouda" })));

        var item = (await host.PullAsync(a, listId, 0)).Lists.Single().Items!.Single();
        Assert.Equal(3000, item.QuantityMilli);
        Assert.Equal("Gouda", item.Note);
    }

    [Fact]
    public async Task Delete_wins_over_later_update_and_tombstone_is_delivered_in_delta()
    {
        var user = await host.CreateUserAsync();
        var listId = await host.CreateListAsync(user);
        var itemId = TestHost.Id();
        await host.SyncAsync(user, TestHost.AddItem(listId, "Butter", itemId));
        var v = (await host.PullAsync(user, listId, 0)).Lists.Single().Version;

        await host.SyncAsync(user, TestHost.Op("item.delete", listId, itemId, new { }));
        var update = await host.SyncAsync(user, TestHost.Op("item.update", listId, itemId, new { name = "Margarine" }));
        Assert.Equal(OpStatus.NotFound, update.Results.Single().Status);

        var delta = (await host.PullAsync(user, listId, v)).Lists.Single();
        var tomb = Assert.Single(delta.Items!);
        Assert.True(tomb.IsDeleted);
        Assert.Empty((await host.PullAsync(user, listId, 0)).Lists.Single().Items!); // full snapshots omit tombstones
    }

    [Fact]
    public async Task Item_limit_is_enforced_and_forces_full_resync()
    {
        var admin = await host.CreateUserAsync("Admin", admin: true);
        var config = host.Get<AppConfigService>();
        await config.UpdateAsync(null, new Dictionary<string, int> { ["itemsPerList"] = 3 }, "test", default);
        try
        {
            var user = await host.CreateUserAsync();
            var listId = await host.CreateListAsync(user);
            var r = await host.SyncAsync(user, [.. Enumerable.Range(0, 4).Select(i => TestHost.AddItem(listId, $"i{i}"))]);
            Assert.Equal(3, r.Results.Count(x => x.Status == OpStatus.Applied));
            var rejected = Assert.Single(r.Results, x => x.Status == OpStatus.Rejected);
            Assert.Equal("limit_reached", rejected.Code);
            Assert.Equal(ChangeStatus.Full, r.Lists.Single(l => l.ListId == listId).Status);
        }
        finally
        {
            await config.UpdateAsync(null, new Dictionary<string, int> { ["itemsPerList"] = 300 }, "test", default);
        }
        _ = admin;
    }

    [Fact]
    public async Task Invalid_payloads_are_rejected_per_operation()
    {
        var user = await host.CreateUserAsync();
        var listId = await host.CreateListAsync(user);
        var r = await host.SyncAsync(user,
            TestHost.Op("item.create", listId, TestHost.Id(), new { name = "" }),
            TestHost.Op("item.create", listId, TestHost.Id(), new { name = "ok", unit = "barrels" }),
            TestHost.Op("item.create", listId, "bad id!", new { name = "ok" }),
            TestHost.Op("item.create", listId, TestHost.Id(), new { name = new string('x', 81) }),
            TestHost.AddItem(listId, "Valid"));
        Assert.Equal(4, r.Results.Count(x => x.Status == OpStatus.Rejected));
        Assert.Single(r.Results, x => x.Status == OpStatus.Applied);
    }

    [Fact]
    public async Task Expired_operations_are_not_applied()
    {
        var user = await host.CreateUserAsync();
        var listId = await host.CreateListAsync(user);
        var old = TestHost.Op("item.create", listId, TestHost.Id(), new { name = "Old" }, DateTimeOffset.UtcNow.AddDays(-60));
        Assert.Equal(OpStatus.Expired, (await host.SyncAsync(user, old)).Results.Single().Status);
    }

    [Fact]
    public async Task Complete_trip_records_history_once_and_removes_purchased_items()
    {
        var user = await host.CreateUserAsync();
        var listId = await host.CreateListAsync(user);
        var milk = TestHost.Id();
        var bread = TestHost.Id();
        await host.SyncAsync(user,
            TestHost.Op("item.create", listId, milk, new { name = "Mléko", isPurchased = true }),
            TestHost.Op("item.create", listId, bread, new { name = "Bread" }));
        var tripId = TestHost.Id();
        var complete = TestHost.Op("list.complete", listId, listId, new { tripId, mode = "remove", prices = new Dictionary<string, long> { [milk] = 129 } });

        Assert.Equal(OpStatus.Applied, (await host.SyncAsync(user, complete)).Results.Single().Status);
        Assert.Equal(OpStatus.Duplicate, (await host.SyncAsync(user, complete)).Results.Single().Status);

        var items = (await host.PullAsync(user, listId, 0)).Lists.Single().Items!;
        Assert.Equal("Bread", Assert.Single(items).Name);

        var products = await host.Get<HistoryService>().GetProductHistoryAsync(user.UserId, default);
        var p = Assert.Single(products);
        Assert.Equal("mleko", p.Key); // normalized like the client (diacritics removed)
        Assert.Equal(1, p.PurchaseCount);
        Assert.Equal(129, p.LastPriceMinor);

        var meta = (await host.PullAsync(user, listId, 0)).Lists.Single().Meta!;
        var trips = await host.Get<HistoryService>().GetTripsAsync(new ListMeta { ListId = listId, CreatedAt = meta.CreatedAt }, null, default);
        var trip = Assert.Single(trips.Items);
        Assert.Equal(129, trip.TotalMinor);
        Assert.Equal(1, trip.ItemCount);
    }

    [Fact]
    public async Task Complete_trip_with_many_items_is_chunked_and_reset_mode_keeps_items()
    {
        var user = await host.CreateUserAsync();
        var listId = await host.CreateListAsync(user);
        var ops = Enumerable.Range(0, 150).Select(i => TestHost.Op("item.create", listId, TestHost.Id(), new { name = $"P{i}", isPurchased = true })).ToList();
        foreach (var chunk in ops.Chunk(75)) await host.SyncAsync(user, chunk);
        var r = await host.SyncAsync(user, TestHost.Op("list.complete", listId, listId, new { tripId = TestHost.Id(), mode = "reset" }));
        Assert.Equal(OpStatus.Applied, r.Results.Single().Status);
        var items = (await host.PullAsync(user, listId, 0)).Lists.Single().Items!;
        Assert.Equal(150, items.Count);
        Assert.All(items, i => Assert.False(i.IsPurchased));
    }

    [Fact]
    public async Task Favourite_is_per_user_and_discovery_returns_accessible_lists()
    {
        var a = await host.CreateUserAsync();
        var b = await host.CreateUserAsync();
        var listId = await host.CreateListAsync(a);
        await host.ShareAsync(a, listId, b);
        await host.SyncAsync(a, TestHost.Op("list.pref", listId, listId, new { isFavourite = true }));

        var discoveredByB = await host.Get<SyncService>().SyncAsync(b, new SyncRequestDto("d", [], [], true), default);
        var forB = Assert.Single(discoveredByB.Lists, l => l.ListId == listId);
        Assert.False(forB.Meta!.IsFavourite);
        Assert.Equal(Roles.Editor, forB.Meta.Role);
        var forA = (await host.PullAsync(a, listId, 0)).Lists.Single();
        Assert.True(forA.Meta!.IsFavourite);
    }

    [Fact]
    public async Task Version_before_purge_watermark_gets_full_snapshot()
    {
        var user = await host.CreateUserAsync();
        var listId = await host.CreateListAsync(user);
        await host.SyncAsync(user, TestHost.AddItem(listId, "A"));
        var v = (await host.PullAsync(user, listId, 0)).Lists.Single().Version;
        await host.Get<ListWriter>().ExecuteAsync(listId, p => { p.Meta!.Version++; p.Meta.PurgedThroughVersion = p.Meta.Version; return []; }, default);
        Assert.Equal(ChangeStatus.Full, (await host.PullAsync(user, listId, v)).Lists.Single().Status);
    }
}
