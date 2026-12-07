using Azure.Data.Tables;
using ShoppingList.Api.Application;
using ShoppingList.Api.Auth;
using ShoppingList.Api.Contracts;
using ShoppingList.Api.Infrastructure;
using ShoppingList.Api.Storage;

namespace ShoppingList.Api.Tests;

[Collection(StorageCollection.Name)]
public sealed class SecurityTests(TestHost host)
{
    [Fact]
    public async Task Knowing_a_list_id_grants_nothing()
    {
        var owner = await host.CreateUserAsync();
        var stranger = await host.CreateUserAsync();
        var listId = await host.CreateListAsync(owner);
        await host.SyncAsync(owner, TestHost.AddItem(listId, "Secret"));

        // Read through sync: "gone", no metadata or items.
        var pulled = (await host.PullAsync(stranger, listId, 0)).Lists.Single();
        Assert.Equal(ChangeStatus.Gone, pulled.Status);
        Assert.Null(pulled.Meta);
        Assert.Null(pulled.Items);

        // Write through sync: not_found (existence not revealed), nothing applied.
        var write = await host.SyncAsync(stranger, TestHost.AddItem(listId, "Injected"),
            TestHost.Op("list.update", listId, listId, new { name = "Pwned" }),
            TestHost.Op("list.delete", listId, listId, new { }),
            TestHost.Op("list.complete", listId, listId, new { tripId = TestHost.Id() }),
            TestHost.Op("list.pref", listId, listId, new { isFavourite = true }));
        Assert.All(write.Results, r => Assert.Equal(OpStatus.NotFound, r.Status));
        var asOwner = (await host.PullAsync(owner, listId, 0)).Lists.Single();
        Assert.Equal("Groceries", asOwner.Meta!.Name);
        Assert.Single(asOwner.Items!);

        // Other endpoints.
        var sharing = host.Get<SharingService>();
        await AssertApi(404, () => sharing.GetMembersAsync(stranger, listId, default));
        await AssertApi(404, () => sharing.CreateListInvitationAsync(stranger, listId, Roles.Editor, null, default));
        await AssertApi(404, () => host.Get<ListAccessService>().RequireAsync(stranger.UserId, listId, Roles.Viewer, default));

        // Discovery never returns it.
        var discovered = await host.Get<SyncService>().SyncAsync(stranger, new SyncRequestDto("d", [], [], true), default);
        Assert.DoesNotContain(discovered.Lists, l => l.ListId == listId);
    }

    [Fact]
    public async Task Viewer_can_read_but_not_modify()
    {
        var owner = await host.CreateUserAsync();
        var viewer = await host.CreateUserAsync();
        var listId = await host.CreateListAsync(owner);
        var itemId = TestHost.Id();
        await host.SyncAsync(owner, TestHost.AddItem(listId, "Tea", itemId));
        await host.ShareAsync(owner, listId, viewer, Roles.Viewer);

        Assert.Single((await host.PullAsync(viewer, listId, 0)).Lists.Single().Items!);
        var r = await host.SyncAsync(viewer, TestHost.AddItem(listId, "Coffee"),
            TestHost.Op("item.update", listId, itemId, new { name = "Coffee" }),
            TestHost.Op("item.delete", listId, itemId, new { }),
            TestHost.Op("list.delete", listId, listId, new { }));
        Assert.All(r.Results, x => Assert.Equal(OpStatus.Forbidden, x.Status));
        Assert.Equal("Tea", (await host.PullAsync(owner, listId, 0)).Lists.Single().Items!.Single().Name);
        // Viewer may still set a personal favourite.
        Assert.Equal(OpStatus.Applied, (await host.SyncAsync(viewer, TestHost.Op("list.pref", listId, listId, new { isFavourite = true }))).Results.Single().Status);
    }

    [Fact]
    public async Task Editor_cannot_delete_list_or_manage_members()
    {
        var owner = await host.CreateUserAsync();
        var editor = await host.CreateUserAsync();
        var third = await host.CreateUserAsync();
        var listId = await host.CreateListAsync(owner);
        await host.ShareAsync(owner, listId, editor);
        await host.ShareAsync(owner, listId, third);
        Assert.Equal(OpStatus.Forbidden, (await host.SyncAsync(editor, TestHost.Op("list.delete", listId, listId, new { }))).Results.Single().Status);
        var sharing = host.Get<SharingService>();
        await AssertApi(403, () => sharing.RemoveMemberAsync(editor, listId, third.UserId, default));
        await AssertApi(403, () => sharing.ChangeRoleAsync(editor, listId, third.UserId, Roles.Owner, default));
        await AssertApi(403, () => sharing.CreateListInvitationAsync(editor, listId, Roles.Editor, null, default));
    }

    [Fact]
    public async Task Removed_member_loses_access_immediately_and_index_is_repaired()
    {
        var owner = await host.CreateUserAsync();
        var member = await host.CreateUserAsync();
        var listId = await host.CreateListAsync(owner);
        await host.ShareAsync(owner, listId, member);
        Assert.Equal(ChangeStatus.Full, (await host.PullAsync(member, listId, 0)).Lists.Single().Status);

        // Simulate a stale index: remove membership but re-add the index row afterwards.
        await host.Get<SharingService>().RemoveMemberAsync(owner, listId, member.UserId, default);
        await host.Get<IMembershipIndexRepository>().UpsertUserListAsync(member.UserId, listId, default);

        var r = await host.Get<SyncService>().SyncAsync(member, new SyncRequestDto("d", [TestHost.AddItem(listId, "late")], [new KnownListDto(listId, 5)], true), default);
        Assert.Equal(OpStatus.NotFound, r.Results.Single().Status);
        Assert.Equal(ChangeStatus.Gone, r.Lists.Single(l => l.ListId == listId).Status);
        Assert.DoesNotContain(await host.Get<IMembershipIndexRepository>().GetUserListsAsync(member.UserId, default), l => l.RowKey == listId);
    }

    [Fact]
    public async Task Last_owner_cannot_leave()
    {
        var owner = await host.CreateUserAsync();
        var listId = await host.CreateListAsync(owner);
        await AssertApi(409, () => host.Get<SharingService>().RemoveMemberAsync(owner, listId, owner.UserId, default));
    }

    [Fact]
    public async Task Household_membership_grants_and_revokes_list_access()
    {
        var owner = await host.CreateUserAsync("Owner");
        var member = await host.CreateUserAsync("Member");
        var households = host.Get<HouseholdService>();
        var sharing = host.Get<SharingService>();
        var h = await households.CreateAsync(owner, "Home", default);
        var listId = await host.CreateListAsync(owner, "Family", h.Id);

        Assert.Equal(ChangeStatus.Gone, (await host.PullAsync(member, listId, 0)).Lists.Single().Status);
        var inv = await sharing.CreateHouseholdInvitationAsync(owner, h.Id, null, default);
        await sharing.AcceptAsync(member, new InvitationRefRequest(inv.Token, null), default);

        var discovered = await host.Get<SyncService>().SyncAsync(member, new SyncRequestDto("d", [], [], true), default);
        var list = Assert.Single(discovered.Lists, l => l.ListId == listId);
        Assert.Equal(Roles.Editor, list.Meta!.Role);
        Assert.Contains(list.Members!, m => m.UserId == member.UserId && m.Source == "household");
        Assert.Equal(OpStatus.Applied, (await host.SyncAsync(member, TestHost.AddItem(listId, "Soap"))).Results.Single().Status);

        await households.RemoveMemberAsync(owner, h.Id, member.UserId, default);
        Assert.Equal(ChangeStatus.Gone, (await host.PullAsync(member, listId, 0)).Lists.Single().Status);
        Assert.Equal(OpStatus.NotFound, (await host.SyncAsync(member, TestHost.AddItem(listId, "More"))).Results.Single().Status);

        // A non-member cannot create a list inside someone else's household.
        var stranger = await host.CreateUserAsync();
        var newId = TestHost.Id();
        var r = await host.SyncAsync(stranger, TestHost.Op("list.create", newId, newId, new { name = "X", colour = "#16a34a", icon = "shopping-cart", householdId = h.Id }));
        Assert.Equal(OpStatus.Forbidden, r.Results.Single().Status);
    }

    [Fact]
    public async Task Invitation_is_single_use_under_concurrency_and_token_is_not_stored()
    {
        var owner = await host.CreateUserAsync();
        var listId = await host.CreateListAsync(owner);
        var sharing = host.Get<SharingService>();
        var inv = await sharing.CreateListInvitationAsync(owner, listId, Roles.Editor, null, default);

        var stored = await host.Get<IInvitationRepository>().GetAsync(Hashing.Sha256Hex(inv.Token), default);
        Assert.NotNull(stored);
        var raw = await host.Get<TableStore>()[Tables.Invitations].GetEntityAsync<TableEntity>(stored!.PartitionKey, stored.RowKey);
        Assert.DoesNotContain(raw.Value, kv => kv.Value is string s && s.Contains(inv.Token, StringComparison.Ordinal));
        Assert.NotEqual(inv.Token, stored.PartitionKey);

        var contenders = new List<CurrentUser>();
        for (var i = 0; i < 6; i++) contenders.Add(await host.CreateUserAsync());
        var outcomes = await Task.WhenAll(contenders.Select(async u =>
        {
            try { await sharing.AcceptAsync(u, new InvitationRefRequest(inv.Token, null), default); return true; }
            catch (ApiException ex) when (ex.Status == System.Net.HttpStatusCode.Conflict) { return false; }
        }));
        Assert.Equal(1, outcomes.Count(x => x));
        var members = await sharing.GetMembersAsync(owner, listId, default);
        Assert.Equal(2, members.Count);
    }

    [Fact]
    public async Task Recipient_specific_and_expired_invitations_are_enforced()
    {
        var owner = await host.CreateUserAsync();
        var intended = await host.CreateUserAsync();
        var other = await host.CreateUserAsync();
        var listId = await host.CreateListAsync(owner);
        var sharing = host.Get<SharingService>();
        var inv = await sharing.CreateListInvitationAsync(owner, listId, Roles.Editor, intended.Email, default);

        await AssertApi(403, () => sharing.AcceptAsync(other, new InvitationRefRequest(inv.Token, null), default));
        // The key alone only works for the addressed recipient.
        await AssertApi(404, () => sharing.AcceptAsync(other, new InvitationRefRequest(null, inv.Key), default));
        var pending = await sharing.ListPendingForMeAsync(intended, default);
        Assert.Contains(pending, p => p.Key == inv.Key && p.IntendedForYou);
        await sharing.AcceptAsync(intended, new InvitationRefRequest(null, inv.Key), default);
        Assert.Empty(await sharing.ListPendingForMeAsync(intended, default));

        // Expired.
        var inv2 = await sharing.CreateListInvitationAsync(owner, listId, Roles.Editor, null, default);
        var repo = host.Get<IInvitationRepository>();
        var e = (await repo.GetAsync(inv2.Key, default))!;
        e.ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        await repo.UpdateAsync(e, default);
        await AssertApi(409, () => sharing.AcceptAsync(other, new InvitationRefRequest(inv2.Token, null), default));

        // Revoked.
        var inv3 = await sharing.CreateListInvitationAsync(owner, listId, Roles.Editor, null, default);
        await sharing.RevokeAsync(owner, inv3.Key, default);
        await AssertApi(409, () => sharing.AcceptAsync(other, new InvitationRefRequest(inv3.Token, null), default));
        await AssertApi(404, () => sharing.AcceptAsync(other, new InvitationRefRequest("not-a-real-token-value-xxxxxxxxxxxx", null), default));
    }

    [Fact]
    public async Task Access_tokens_are_validated_and_disabled_users_are_rejected()
    {
        var tokens = host.Get<TokenService>();
        var authn = host.Get<RequestAuthenticator>();
        var user = await host.CreateUserAsync();
        var token = tokens.Create(user.UserId, "sess");
        Assert.Equal(user.UserId, (await authn.AuthenticateAsync(TestHost.Request(token), default)).UserId);

        await AssertApi(401, () => authn.AuthenticateAsync(TestHost.Request(null), default));
        await AssertApi(401, () => authn.AuthenticateAsync(TestHost.Request(token[..^4] + "AAAA"), default));
        // Token signed with another key.
        var otherKey = new TokenService(Microsoft.Extensions.Options.Options.Create(new AuthOptions { SigningKey = Convert.ToBase64String(new byte[32]) }), TimeProvider.System);
        await AssertApi(401, () => authn.AuthenticateAsync(TestHost.Request(otherKey.Create(user.UserId, "s")), default));
        // alg=none.
        var parts = token.Split('.');
        var none = Hashing.Base64Url("{\"alg\":\"none\",\"typ\":\"JWT\"}"u8.ToArray()) + "." + parts[1] + ".";
        await AssertApi(401, () => authn.AuthenticateAsync(TestHost.Request(none), default));

        var users = host.Get<IUserRepository>();
        var entity = (await users.GetAsync(user.UserId, default))!;
        entity.Status = "Disabled";
        await users.UpdateAsync(entity, default);
        host.Get<UserStatusCache>().Invalidate(user.UserId);
        await AssertApi(403, () => authn.AuthenticateAsync(TestHost.Request(token), default));
    }

    [Fact]
    public async Task Refresh_tokens_rotate_and_reuse_after_grace_revokes_the_session()
    {
        var sessions = host.Get<SessionService>();
        var user = await host.CreateUserAsync();
        var t1 = await sessions.CreateAsync(user.UserId, "test", default);
        var r1 = await sessions.RefreshAsync(t1, default);
        Assert.NotNull(r1?.NewRefreshToken);
        // Old token within the grace window (parallel tabs) is tolerated without rotation.
        var parallel = await sessions.RefreshAsync(t1, default);
        Assert.NotNull(parallel);
        Assert.Null(parallel!.NewRefreshToken);

        // Simulate reuse after the grace window: the session is revoked.
        var repo = host.Get<ISessionRepository>();
        var (uid, sid, _) = SessionService.Parse(t1)!.Value;
        var s = (await repo.GetAsync(uid, sid, default))!;
        s.RotatedAt = DateTimeOffset.UtcNow.AddMinutes(-10);
        await repo.UpdateAsync(s, default);
        Assert.Null(await sessions.RefreshAsync(t1, default));
        Assert.Null(await sessions.RefreshAsync(r1!.NewRefreshToken, default)); // whole session gone

        Assert.Null(await sessions.RefreshAsync("garbage", default));
        Assert.Null(await sessions.RefreshAsync($"{user.UserId}.{TestHost.Id()}.{Hashing.RandomToken()}", default));
    }

    [Theory]
    [InlineData("https://fcm.googleapis.com/fcm/send/abc", true)]
    [InlineData("https://updates.push.services.mozilla.com/wpush/v2/abc", true)]
    [InlineData("https://web.push.apple.com/abc", true)]
    [InlineData("https://wns2-db5p.notify.windows.com/w/?token=abc", true)]
    [InlineData("http://fcm.googleapis.com/fcm/send/abc", false)]
    [InlineData("https://169.254.169.254/metadata", false)]
    [InlineData("https://localhost/abc", false)]
    [InlineData("https://evil.example.com/fcm.googleapis.com", false)]
    [InlineData("https://fcm.googleapis.com.evil.example/x", false)]
    [InlineData("https://fcm.googleapis.com:8443/x", false)]
    [InlineData("https://user:pw@fcm.googleapis.com/x", false)]
    public void Push_endpoints_are_restricted_to_known_push_services(string endpoint, bool allowed) =>
        Assert.Equal(allowed, PushSubscriptionService.IsAllowedEndpoint(endpoint));

    [Fact]
    public void Dev_auth_cannot_be_enabled_outside_local_development()
    {
        Assert.False(new DevAuthGuard(false, "Production", null, "x").Enabled);
        Assert.True(new DevAuthGuard(true, "Development", TestHost.Emulator, null).Enabled);
        Assert.Throws<InvalidOperationException>(() => new DevAuthGuard(true, "Production", TestHost.Emulator, null));
        Assert.Throws<InvalidOperationException>(() => new DevAuthGuard(true, "Development", "DefaultEndpointsProtocol=https;AccountName=prod;AccountKey=xyz;EndpointSuffix=core.windows.net", null));
        Assert.Throws<InvalidOperationException>(() => new DevAuthGuard(true, "Development", null, null));
        Assert.Throws<InvalidOperationException>(() => new DevAuthGuard(true, "Development", TestHost.Emulator, "azure-instance"));
    }

    [Fact]
    public async Task Admin_endpoints_require_admin()
    {
        var user = await host.CreateUserAsync();
        var admin = host.Get<AdminService>();
        await AssertApi(403, () => admin.ListUsersAsync(user, null, default));
        await AssertApi(403, () => admin.UpdateConfigAsync(user, new AdminConfigPatch("Public", null), default));
        await AssertApi(403, () => admin.AddAllowlistAsync(user, "x@example.test", default));
        var realAdmin = await host.CreateUserAsync("Admin", admin: true);
        await AssertApi(409, () => admin.UpdateUserAsync(realAdmin, realAdmin.UserId, new AdminUserPatch("Disabled", null), default));
    }

    internal static async Task AssertApi(int status, Func<Task> action)
    {
        var ex = await Assert.ThrowsAsync<ApiException>(action);
        Assert.Equal(status, (int)ex.Status);
    }
}
