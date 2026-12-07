using Azure;
using Microsoft.Extensions.Logging;
using ShoppingList.Api.Application;
using ShoppingList.Api.Storage;

namespace ShoppingList.Api.Notifications;

/// <summary>
/// Processes queued notification work. List notifications are aggregated: the NOTIFY outbox row is
/// claimed (deleted with its ETag) and turned into at most one push per recipient. Delivery is
/// at-most-once by design (a crash after the claim loses that summary, never duplicates it).
/// Push payloads contain only short summaries — never item contents.
/// </summary>
public sealed class NotificationService(
    TableStore store,
    IShoppingListRepository lists,
    IInvitationRepository invitations,
    IUserIdentityRepository identities,
    IUserPreferencesRepository prefs,
    IPushSubscriptionRepository subscriptions,
    IUserRepository users,
    ListAccessService access,
    AppConfigService config,
    IPushSender sender,
    TimeProvider clock,
    ILogger<NotificationService> logger)
{
    public async Task ProcessAsync(NotificationMessage message, CancellationToken ct)
    {
        switch (message.Kind)
        {
            case "list" when Keys.IsValidId(message.ListId): await ProcessListAsync(message.ListId!, ct); break;
            case "invitation" when message.Type is { Length: 64 }: await ProcessInvitationAsync(message.Type, ct); break;
            default: logger.LogWarning("Ignoring unknown notification message kind {Kind}", message.Kind); break;
        }
    }

    private async Task ProcessListAsync(string listId, CancellationToken ct)
    {
        NotifyOutbox? outbox = null;
        for (var attempt = 0; attempt < 5 && outbox is null; attempt++)
        {
            var p = await lists.LoadAsync(listId, ct);
            if (p.Notify is null) return; // already processed (duplicate message)
            try
            {
                await store[Tables.ShoppingLists].DeleteEntityAsync(listId, Keys.Notify, p.Notify.ETag, ct);
                outbox = p.Notify;
            }
            catch (RequestFailedException ex) when (ex.Status == 412)
            {
                // More activity arrived meanwhile: retry with the merged row.
            }
            catch (RequestFailedException ex) when (ex.Status == 404)
            {
                return;
            }
        }
        if (outbox is null) return;

        var partition = await lists.LoadAsync(listId, ct);
        if (partition.Meta is null || partition.Meta.IsDeleted) return;
        var members = await access.BuildMembersAsync(partition.Meta, partition.Members.Values, null, ct);
        var names = members.ToDictionary(m => m.UserId, m => m.DisplayName);

        foreach (var recipient in members)
        {
            var others = outbox.Counts.Where(c => c.Key != recipient.UserId).ToList();
            if (others.Count == 0) continue;
            var rows = await prefs.GetNotificationRowsAsync(recipient.UserId, ct);
            var settings = PreferencesService.ToSettings(rows);
            if (!settings.Enabled || settings.MutedLists.Contains(listId)) continue;

            var added = others.Sum(o => o.Value.Added);
            var changed = others.Sum(o => o.Value.Changed);
            var trips = others.Sum(o => o.Value.Trips);
            var user = await users.GetAsync(recipient.UserId, ct);
            if (user is null || user.Status != "Active") continue;
            var lang = user.PreferredLanguage;
            var actor = others.Count == 1 ? names.GetValueOrDefault(others[0].Key, "?") : NotificationTexts.SeveralPeople(lang, others.Count);
            string? body = null, type = null;
            if (trips > 0 && settings.TripCompleted) { body = NotificationTexts.TripCompleted(lang, actor, partition.Meta.Name); type = "trip"; }
            else if (added > 0 && settings.ItemsAdded) { body = NotificationTexts.ItemsAdded(lang, actor, added, partition.Meta.Name); type = "items"; }
            else if ((changed > 0 || added > 0) && settings.ListChanged) { body = NotificationTexts.ListChanged(lang, actor, partition.Meta.Name); type = "changed"; }
            if (body is null) continue;
            await DeliverAsync(recipient.UserId, rows, new PushPayload(partition.Meta.Name, body, $"/lists/{listId}", listId, type!, "list-" + listId[..Math.Min(listId.Length, 27)]), ct);
        }
    }

    private async Task ProcessInvitationAsync(string tokenHash, CancellationToken ct)
    {
        var inv = await invitations.GetAsync(tokenHash, ct);
        if (inv is null || inv.Status != "Pending" || inv.RecipientEmailHash is null) return;
        var identity = await identities.FindAsync("email:" + inv.RecipientEmailHash, ct);
        if (identity is null) return; // recipient not registered yet: they see the invitation after signing in
        var user = await users.GetAsync(identity.UserId, ct);
        if (user is null || user.Status != "Active") return;
        var rows = await prefs.GetNotificationRowsAsync(user.UserId, ct);
        var settings = PreferencesService.ToSettings(rows);
        if (!settings.Enabled || !(inv.Kind == "household" ? settings.Household : settings.Invitations)) return;
        await DeliverAsync(user.UserId, rows, new PushPayload(
            NotificationTexts.InvitationTitle(user.PreferredLanguage), NotificationTexts.Invitation(user.PreferredLanguage, inv.CreatedByName, inv.TargetName),
            "/settings", null, "invitation", "invitation"), ct);
    }

    private async Task DeliverAsync(string userId, List<NotificationPreferenceEntity> rows, PushPayload payload, CancellationToken ct)
    {
        var subs = (await subscriptions.ListAsync(userId, ct)).Where(s => s.Enabled).ToList();
        if (subs.Count == 0) return;
        if (!await TryConsumeDailyQuotaAsync(userId, rows, ct)) return;
        foreach (var s in subs)
        {
            var result = await sender.SendAsync(s, payload, ct);
            switch (result)
            {
                case PushResult.Delivered: await subscriptions.MarkDeliveredAsync(userId, s.RowKey, clock.GetUtcNow(), ct); break;
                case PushResult.Gone: await subscriptions.DeleteAsync(userId, s.RowKey, ct); break;
                default: logger.LogInformation("Push delivery failed for one device of user {UserId}", userId); break;
            }
        }
    }

    /// <summary>Durable per-user daily cap (cost and spam protection).</summary>
    private async Task<bool> TryConsumeDailyQuotaAsync(string userId, List<NotificationPreferenceEntity> rows, CancellationToken ct)
    {
        var limit = (await config.LimitsAsync(ct)).NotificationsPerUserPerDay;
        var today = Keys.MaintenanceDay(clock.GetUtcNow());
        var row = rows.FirstOrDefault(r => r.RowKey == Keys.Daily);
        for (var attempt = 0; attempt < 3; attempt++)
        {
            row ??= new NotificationPreferenceEntity { PartitionKey = userId, RowKey = Keys.Daily };
            if (row.Day != today) { row.Day = today; row.Count = 0; }
            if (row.Count >= limit) return false;
            row.Count++;
            if (await prefs.TryUpdateDailyAsync(row, ct)) return true;
            row = (await prefs.GetNotificationRowsAsync(userId, ct)).FirstOrDefault(r => r.RowKey == Keys.Daily);
        }
        return false;
    }
}
