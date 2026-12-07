using Azure.Data.Tables;
using Microsoft.Extensions.Logging;
using ShoppingList.Api.Contracts;
using ShoppingList.Api.Infrastructure;
using ShoppingList.Api.Notifications;
using ShoppingList.Api.Storage;

namespace ShoppingList.Api.Application;

/// <summary>List membership management and invitations (lists and households).</summary>
public sealed class SharingService(
    IShoppingListRepository lists,
    IInvitationRepository invitations,
    IMembershipIndexRepository index,
    IHouseholdRepository households,
    IMaintenanceRepository maintenance,
    ListAccessService access,
    ListWriter writer,
    AppConfigService config,
    INotificationQueue notifications,
    TimeProvider clock,
    ILogger<SharingService> logger)
{
    private const int MaxActiveInvitationsPerTarget = 20;

    // ------------------------------------------------------------------ members

    public async Task<List<MemberDto>> GetMembersAsync(CurrentUser user, string listId, CancellationToken ct)
    {
        var acc = await access.RequireAsync(user.UserId, listId, Roles.Viewer, ct);
        var p = await lists.LoadAsync(listId, ct);
        return await access.BuildMembersAsync(acc.Meta, p.Members.Values, null, ct);
    }

    public async Task ChangeRoleAsync(CurrentUser user, string listId, string targetUserId, string role, CancellationToken ct)
    {
        Keys.RequireId(targetUserId, "userId");
        if (!Roles.IsValidListRole(role)) throw ApiException.BadRequest();
        await access.RequireAsync(user.UserId, listId, Roles.Owner, ct);
        ApiException? error = null;
        await writer.ExecuteAsync(listId, p =>
        {
            error = null;
            if (!p.Members.TryGetValue(targetUserId, out var m)) { error = ApiException.NotFound(); return null; }
            if (m.Role == role) return null;
            if (m.Role == Roles.Owner && p.Members.Values.Count(x => x.Role == Roles.Owner) <= 1) { error = ApiException.Conflict("last_owner"); return null; }
            p.Meta!.Version++;
            m.Role = role;
            m.Version = p.Meta.Version;
            return [new(TableTransactionActionType.UpdateReplace, m.ToTable(listId), Azure.ETag.All)];
        }, ct);
        if (error is not null) throw error;
    }

    /// <summary>Owners remove other members; any member may remove themselves (leave). The last owner cannot leave.</summary>
    public async Task RemoveMemberAsync(CurrentUser user, string listId, string targetUserId, CancellationToken ct)
    {
        Keys.RequireId(targetUserId, "userId");
        var self = targetUserId == user.UserId;
        await access.RequireAsync(user.UserId, listId, self ? Roles.Viewer : Roles.Owner, ct);
        ApiException? error = null;
        await writer.ExecuteAsync(listId, p =>
        {
            error = null;
            if (!p.Members.TryGetValue(targetUserId, out var m)) { error = self ? ApiException.Conflict("household_member") : ApiException.NotFound(); return null; }
            if (m.Role == Roles.Owner && p.Members.Values.Count(x => x.Role == Roles.Owner) <= 1) { error = ApiException.Conflict("last_owner"); return null; }
            p.Meta!.Version++;
            p.Members.Remove(targetUserId);
            return [new(TableTransactionActionType.Delete, new TableEntity(listId, Keys.Member(targetUserId)), Azure.ETag.All)];
        }, ct);
        if (error is not null) throw error;
        await index.RemoveUserListAsync(targetUserId, listId, ct);
    }

    /// <summary>Adds (or upgrades, never downgrades) a direct member. Idempotent.</summary>
    private async Task AddListMemberAsync(string listId, string userId, string displayName, string role, string invitedBy, CancellationToken ct)
    {
        var limits = await config.LimitsAsync(ct);
        ApiException? error = null;
        var result = await writer.ExecuteAsync(listId, p =>
        {
            error = null;
            if (p.Meta!.IsDeleted) { error = ApiException.NotFound(); return null; }
            if (p.Members.TryGetValue(userId, out var existing))
            {
                if (Roles.Rank(existing.Role) >= Roles.Rank(role)) return null;
                existing.Role = role;
            }
            else
            {
                if (p.Members.Count >= limits.MembersPerList) { error = ApiException.Limit("member_limit_reached"); return null; }
                existing = new ListMember { UserId = userId, Role = role, DisplayName = displayName, JoinedAt = clock.GetUtcNow(), InvitedBy = invitedBy };
                p.Members[userId] = existing;
            }
            p.Meta.Version++;
            existing.Version = p.Meta.Version;
            return [new(TableTransactionActionType.UpsertReplace, existing.ToTable(listId))];
        }, ct);
        if (result is null) throw ApiException.NotFound();
        if (error is not null) throw error;
        await index.UpsertUserListAsync(userId, listId, ct);
    }

    // ------------------------------------------------------------------ invitations

    public async Task<InvitationCreatedDto> CreateListInvitationAsync(CurrentUser user, string listId, string role, string? recipientEmail, CancellationToken ct)
    {
        if (role is not (Roles.Editor or Roles.Viewer)) throw ApiException.BadRequest();
        var acc = await access.RequireAsync(user.UserId, listId, Roles.Owner, ct);
        if (acc.Meta.HouseholdId is not null) throw ApiException.Conflict("household_list");
        return await CreateInvitationAsync(user, "list", listId, acc.Meta.Name, role, recipientEmail, ct);
    }

    public async Task<InvitationCreatedDto> CreateHouseholdInvitationAsync(CurrentUser user, string householdId, string? recipientEmail, CancellationToken ct)
    {
        Keys.RequireId(householdId, "householdId");
        var h = await access.GetHouseholdAsync(householdId, null, ct) ?? throw ApiException.NotFound();
        if (!h.Members.TryGetValue(user.UserId, out var me)) throw ApiException.NotFound();
        if (me.Role != "owner") throw ApiException.Forbidden();
        return await CreateInvitationAsync(user, "household", householdId, h.Name ?? "", "member", recipientEmail, ct);
    }

    private async Task<InvitationCreatedDto> CreateInvitationAsync(CurrentUser user, string kind, string targetId, string targetName, string role, string? recipientEmail, CancellationToken ct)
    {
        string? email = null;
        if (!string.IsNullOrWhiteSpace(recipientEmail))
        {
            email = Hashing.NormalizeEmail(recipientEmail);
            if (email.Length > 254 || !System.Net.Mail.MailAddress.TryCreate(email, out _)) throw ApiException.BadRequest("invalid_email");
        }
        var now = clock.GetUtcNow();
        var active = (await invitations.ListByTargetAsync(targetId, ct)).Count(i => i.Status == "Pending" && i.ExpiresAt > now);
        if (active >= MaxActiveInvitationsPerTarget) throw ApiException.Limit("invitation_limit_reached");

        var limits = await config.LimitsAsync(ct);
        var token = Hashing.RandomToken(); // 256 bits; only its hash is stored
        var inv = new InvitationEntity
        {
            TokenHash = Hashing.Sha256Hex(token), Kind = kind, TargetId = targetId, TargetName = targetName, Role = role,
            CreatedBy = user.UserId, CreatedByName = user.DisplayName, CreatedAt = now, ExpiresAt = now.AddDays(Math.Clamp(limits.InvitationExpiryDays, 1, 30)),
            RecipientEmail = email, RecipientEmailHash = email is null ? null : Hashing.EmailHash(email), Status = "Pending",
        };
        await invitations.CreateAsync(inv, ct);
        await maintenance.ScheduleAsync(inv.ExpiresAt.AddDays(1), "expire-invitation", inv.TokenHash, ct);
        if (inv.RecipientEmailHash is not null)
            await notifications.EnqueueAsync(new NotificationMessage("invitation", null, null, null, null, null, inv.TokenHash), TimeSpan.Zero, ct);
        return new InvitationCreatedDto(token, inv.TokenHash, inv.ExpiresAt);
    }

    public async Task<List<ActiveInvitationDto>> ListActiveInvitationsAsync(CurrentUser user, string listId, CancellationToken ct)
    {
        await access.RequireAsync(user.UserId, listId, Roles.Owner, ct);
        var now = clock.GetUtcNow();
        return [.. (await invitations.ListByTargetAsync(listId, ct))
            .Where(i => i.Status == "Pending" && i.ExpiresAt > now)
            .OrderByDescending(i => i.CreatedAt)
            .Select(i => new ActiveInvitationDto(i.TokenHash, i.Role, i.RecipientEmail, i.CreatedAt, i.ExpiresAt))];
    }

    public async Task<List<InvitationInfoDto>> ListPendingForMeAsync(CurrentUser user, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        return [.. (await invitations.ListByRecipientAsync(user.EmailHash, ct))
            .Where(i => i.Status == "Pending" && i.ExpiresAt > now)
            .Select(i => ToInfo(i, user, now))];
    }

    public async Task<InvitationInfoDto> PreviewAsync(CurrentUser user, string? token, CancellationToken ct)
    {
        var inv = await ResolveAsync(user, token, null, ct);
        return ToInfo(inv, user, clock.GetUtcNow());
    }

    private static InvitationInfoDto ToInfo(InvitationEntity i, CurrentUser user, DateTimeOffset now) => new(
        i.TokenHash, i.Kind, i.TargetId, i.TargetName, i.CreatedByName, i.Role, i.ExpiresAt,
        i.Status == "Pending" && i.ExpiresAt <= now ? "expired" : i.Status.ToLowerInvariant() switch { "accepting" => "pending", var s => s },
        i.RecipientEmailHash is null || i.RecipientEmailHash == user.EmailHash);

    /// <summary>
    /// Token holders may use any invitation not addressed to someone else; the key (token hash) alone is
    /// only accepted for invitations addressed to the caller's verified email (pending-invitations list).
    /// </summary>
    private async Task<InvitationEntity> ResolveAsync(CurrentUser user, string? token, string? key, CancellationToken ct)
    {
        InvitationEntity? inv;
        if (!string.IsNullOrEmpty(token))
        {
            if (token.Length > 200) throw ApiException.NotFound("invitation_not_found");
            inv = await invitations.GetAsync(Hashing.Sha256Hex(token), ct);
        }
        else if (!string.IsNullOrEmpty(key) && key.Length == 64 && key.All(char.IsAsciiHexDigitLower))
        {
            inv = await invitations.GetAsync(key, ct);
            if (inv is not null && inv.RecipientEmailHash != user.EmailHash) inv = null;
        }
        else throw ApiException.BadRequest();
        return inv ?? throw ApiException.NotFound("invitation_not_found");
    }

    public async Task<AcceptedDto> AcceptAsync(CurrentUser user, InvitationRefRequest r, CancellationToken ct)
    {
        var inv = await ResolveAsync(user, r.Token, r.Key, ct);
        var now = clock.GetUtcNow();
        if (inv.RecipientEmailHash is not null && inv.RecipientEmailHash != user.EmailHash) throw ApiException.Forbidden("invitation_not_for_you");
        if (inv.Status == "Accepted" && inv.AcceptedBy == user.UserId) return new AcceptedDto(inv.Kind, inv.TargetId); // idempotent
        var resuming = inv.Status == "Accepting" && inv.AcceptedBy == user.UserId; // a previous attempt was interrupted
        if (!resuming)
        {
            if (inv.Status != "Pending") throw ApiException.Conflict("invitation_" + inv.Status.ToLowerInvariant());
            if (inv.ExpiresAt <= now) throw ApiException.Conflict("invitation_expired");
            // Claim (single use): conditional update on the ETag; a concurrent accept fails here.
            inv.Status = "Accepting";
            inv.AcceptedBy = user.UserId;
            inv.AcceptedAt = now;
            try
            {
                await invitations.UpdateAsync(inv, ct);
            }
            catch (ConcurrencyException)
            {
                throw ApiException.Conflict("invitation_used");
            }
        }

        try
        {
            if (inv.Kind == "list")
            {
                await AddListMemberAsync(inv.TargetId, user.UserId, user.DisplayName, inv.Role, inv.CreatedBy, ct);
            }
            else
            {
                var h = await access.GetHouseholdAsync(inv.TargetId, null, ct) ?? throw ApiException.NotFound();
                if (!h.Members.ContainsKey(user.UserId))
                {
                    var limits = await config.LimitsAsync(ct);
                    if ((await index.GetUserHouseholdsAsync(user.UserId, ct)).Count >= limits.HouseholdsPerUser) throw ApiException.Limit("household_limit_reached");
                    var member = new HouseholdMember(user.UserId, "member", user.DisplayName, now);
                    await households.UpsertMemberAsync(inv.TargetId, member, ct);
                }
                await index.UpsertUserHouseholdAsync(user.UserId, new UserHouseholdEntity
                {
                    HouseholdId = inv.TargetId, HouseholdName = h.Name ?? "", MembershipRole = h.Members.GetValueOrDefault(user.UserId)?.Role ?? "member", JoinedAt = now,
                }, ct);
            }
        }
        catch (ApiException)
        {
            // Release the claim so the invitation remains usable (e.g. after a limit error).
            inv.Status = "Pending";
            inv.AcceptedBy = null;
            inv.AcceptedAt = null;
            try { await invitations.UpdateAsync(inv, ct); } catch (ConcurrencyException) { }
            throw;
        }

        inv.Status = "Accepted";
        await invitations.UpdateAsync(inv, ct);
        await invitations.RemoveIndexesAsync(inv, ct);
        return new AcceptedDto(inv.Kind, inv.TargetId);
    }

    public async Task RejectAsync(CurrentUser user, InvitationRefRequest r, CancellationToken ct)
    {
        var inv = await ResolveAsync(user, r.Token, r.Key, ct);
        if (inv.Status != "Pending") return;
        if (inv.RecipientEmailHash is not null && inv.RecipientEmailHash != user.EmailHash) throw ApiException.Forbidden("invitation_not_for_you");
        inv.Status = "Rejected";
        try
        {
            await invitations.UpdateAsync(inv, ct);
        }
        catch (ConcurrencyException)
        {
            throw ApiException.Conflict();
        }
        await invitations.RemoveIndexesAsync(inv, ct);
    }

    /// <summary>Creator, list owner or household owner may revoke.</summary>
    public async Task RevokeAsync(CurrentUser user, string key, CancellationToken ct)
    {
        if (key.Length != 64 || !key.All(char.IsAsciiHexDigitLower)) throw ApiException.NotFound();
        var inv = await invitations.GetAsync(key, ct) ?? throw ApiException.NotFound();
        var allowed = inv.CreatedBy == user.UserId;
        if (!allowed && inv.Kind == "list") allowed = (await access.GetAsync(user.UserId, inv.TargetId, null, ct))?.Role == Roles.Owner;
        if (!allowed && inv.Kind == "household")
            allowed = (await access.GetHouseholdAsync(inv.TargetId, null, ct))?.Members.GetValueOrDefault(user.UserId)?.Role == "owner";
        if (!allowed) throw ApiException.NotFound();
        if (inv.Status is "Pending")
        {
            inv.Status = "Revoked";
            try
            {
                await invitations.UpdateAsync(inv, ct);
            }
            catch (ConcurrencyException)
            {
                throw ApiException.Conflict();
            }
        }
        await invitations.RemoveIndexesAsync(inv, ct);
        logger.LogInformation("Invitation revoked by {UserId}", user.UserId);
    }
}
