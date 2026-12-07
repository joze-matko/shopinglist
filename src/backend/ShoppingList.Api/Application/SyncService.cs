using Azure.Data.Tables;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ShoppingList.Api.Contracts;
using ShoppingList.Api.Infrastructure;
using ShoppingList.Api.Notifications;
using ShoppingList.Api.Storage;

namespace ShoppingList.Api.Application;

/// <summary>
/// Offline synchronization: applies client operations idempotently and returns list changes.
///
/// Guarantees (see docs/sync.md):
///  • every operation is applied at most once (OP:{opId} record written in the same transaction);
///  • a list's version increases with every committed transaction (META ETag = partition lock);
///  • conflicts resolve field-by-field in server order (last committed writer wins), deletes win over
///    later updates (tombstones), and a rejected operation forces a full resync of that list;
///  • authorization is re-evaluated for every operation and every returned list.
/// </summary>
public sealed class SyncService(
    IShoppingListRepository lists,
    IMembershipIndexRepository index,
    IHouseholdRepository households,
    IMaintenanceRepository maintenance,
    ListAccessService access,
    AppConfigService config,
    HistoryService history,
    INotificationQueue notifications,
    IOptions<PushOptions> pushOptions,
    TimeProvider clock,
    ILogger<SyncService> logger)
{
    private const int OpsPerTransaction = 40;   // each op touches ≤ 1 entity + its OP record (≤ 82 + META + NOTIFY)
    private const int ItemsPerTransaction = 90;
    private const int MaxKnownLists = 500;
    private static readonly HashSet<string> KnownTypes =
        ["list.create", "list.update", "list.delete", "list.pref", "item.create", "item.update", "item.delete", "list.complete"];

    private sealed class Context(CurrentUser user, Limits limits)
    {
        public CurrentUser User { get; } = user;
        public Limits Limits { get; } = limits;
        public AccessCache Cache { get; } = new();
        public Dictionary<string, OperationResultDto> Results { get; } = [];
        public HashSet<string> ForceFull { get; } = [];
        public HashSet<string> Touched { get; } = [];
    }

    public async Task<SyncResponseDto> SyncAsync(CurrentUser user, SyncRequestDto request, CancellationToken ct)
    {
        Keys.RequireId(request.DeviceId, "deviceId");
        var limits = await config.LimitsAsync(ct);
        var ops = request.Operations ?? [];
        var known = request.Lists ?? [];
        if (ops.Count > limits.SyncBatchSize) throw ApiException.BadRequest("batch_too_large");
        if (known.Count > MaxKnownLists) throw ApiException.BadRequest("too_many_lists");

        var ctx = new Context(user, limits);
        var seen = new HashSet<string>();
        var valid = new List<OperationDto>();
        foreach (var op in ops)
        {
            if (!Keys.IsValidId(op.OpId)) { ctx.Results[op.OpId ?? ""] = Result(op.OpId ?? "", OpStatus.Rejected, "validation_failed"); continue; }
            if (!seen.Add(op.OpId!)) continue; // same op twice in one request: the first occurrence decides
            if (!Keys.IsValidId(op.ListId) || !Keys.IsValidId(op.EntityId) || !KnownTypes.Contains(op.Type ?? ""))
            {
                ctx.Results[op.OpId!] = Result(op.OpId!, OpStatus.Rejected, "validation_failed");
                continue;
            }
            if (op.ClientTime < clock.GetUtcNow().AddDays(-limits.IdempotencyRetentionDays))
            {
                // Older than the idempotency window: a retry could no longer be detected safely.
                ctx.Results[op.OpId!] = Result(op.OpId!, OpStatus.Expired, "operation_expired");
                ctx.ForceFull.Add(op.ListId);
                continue;
            }
            valid.Add(op);
        }

        foreach (var group in valid.GroupBy(o => o.ListId))
        {
            ctx.Touched.Add(group.Key);
            await ProcessListAsync(ctx, group.Key, [.. group], ct);
        }

        var results = ops.Where(o => o.OpId is not null && ctx.Results.ContainsKey(o.OpId)).Select(o => ctx.Results[o.OpId]).DistinctBy(r => r.OpId).ToList();
        var changes = await BuildChangesAsync(ctx, known, request.Discover, ct);
        return new SyncResponseDto(results, changes, clock.GetUtcNow());
    }

    private static ApiException Busy() => new(System.Net.HttpStatusCode.ServiceUnavailable, "busy");

    private static OperationResultDto Result(string opId, string status, string? code = null, long? version = null) => new(opId, status, code, version);

    // ------------------------------------------------------------------ operations

    private async Task ProcessListAsync(Context ctx, string listId, List<OperationDto> ops, CancellationToken ct)
    {
        var remaining = new List<OperationDto>();
        foreach (var op in ops)
        {
            switch (op.Type)
            {
                case "list.create": ctx.Results[op.OpId] = await CreateListAsync(ctx, op, ct); break;
                case "list.pref": ctx.Results[op.OpId] = await SetPreferenceAsync(ctx, op, ct); break;
                default: remaining.Add(op); break;
            }
        }

        var i = 0;
        while (i < remaining.Count)
        {
            if (remaining[i].Type == "list.complete")
            {
                ctx.Results[remaining[i].OpId] = await CompleteAsync(ctx, remaining[i], ct);
                i++;
                continue;
            }
            var chunk = remaining.Skip(i).TakeWhile(o => o.Type != "list.complete").Take(OpsPerTransaction).ToList();
            await ApplyChunkAsync(ctx, listId, chunk, ct);
            i += chunk.Count;
        }
    }

    private async Task<OperationResultDto> CreateListAsync(Context ctx, OperationDto op, CancellationToken ct)
    {
        var listId = op.ListId;
        if (op.EntityId != listId) return Result(op.OpId, OpStatus.Rejected, "validation_failed");
        var existing = await lists.GetOpRecordsAsync(listId, [op.OpId], ct);
        if (existing.TryGetValue(op.OpId, out var rec)) return Replay(op.OpId, rec);

        string name, colour, icon, currency;
        string? householdId;
        try
        {
            name = Payload.RequireText(Payload.Str(op.Payload, "name"), 60);
            colour = Payload.Colour(Payload.Str(op.Payload, "colour"));
            icon = Payload.Icon(Payload.Str(op.Payload, "icon"));
            currency = Payload.Currency(Payload.Str(op.Payload, "currency") ?? "EUR");
            householdId = Payload.Str(op.Payload, "householdId");
            if (householdId is not null && !Keys.IsValidId(householdId)) throw new OpRejectedException("validation_failed");
        }
        catch (OpRejectedException ex)
        {
            return Result(op.OpId, OpStatus.Rejected, ex.Code);
        }

        if (await index.CountUserListsAsync(ctx.User.UserId, ct) >= ctx.Limits.ListsPerUser)
            return Result(op.OpId, OpStatus.Rejected, "limit_reached");
        if (householdId is not null)
        {
            var h = await access.GetHouseholdAsync(householdId, ctx.Cache, ct);
            if (h is null || !h.Members.ContainsKey(ctx.User.UserId)) return Result(op.OpId, OpStatus.Forbidden, "forbidden");
        }

        var now = clock.GetUtcNow();
        var meta = new ListMeta
        {
            ListId = listId, HouseholdId = householdId, OwnerId = ctx.User.UserId, Name = name, Colour = colour, Icon = icon,
            Currency = currency, Version = 1, CreatedAt = now, UpdatedAt = now,
        };
        var owner = new ListMember { UserId = ctx.User.UserId, Role = Roles.Owner, DisplayName = ctx.User.DisplayName, JoinedAt = now, Version = 1 };
        try
        {
            await lists.SubmitAsync(
            [
                new(TableTransactionActionType.Add, meta.ToTable()),
                new(TableTransactionActionType.Add, owner.ToTable(listId)),
                new(TableTransactionActionType.Add, new OpRecord(op.OpId, OpStatus.Applied, null, 1, now).ToTable(listId, ctx.User.UserId)),
            ], ct);
        }
        catch (ConcurrencyException)
        {
            // Either a concurrent retry of the same op (→ duplicate) or an id collision (→ rejected).
            var again = await lists.GetOpRecordsAsync(listId, [op.OpId], ct);
            return again.TryGetValue(op.OpId, out var r) ? Replay(op.OpId, r) : Result(op.OpId, OpStatus.Rejected, "conflict");
        }
        // Secondary indexes after the authoritative write (repairable if this fails).
        await index.UpsertUserListAsync(ctx.User.UserId, listId, ct);
        if (householdId is not null) await households.AddListAsync(householdId, listId, ct);
        return Result(op.OpId, OpStatus.Applied, null, 1);
    }

    private async Task<OperationResultDto> SetPreferenceAsync(Context ctx, OperationDto op, CancellationToken ct)
    {
        var fav = Payload.Bool(op.Payload, "isFavourite");
        if (fav is null) return Result(op.OpId, OpStatus.Rejected, "validation_failed");
        var acc = await access.GetAsync(ctx.User.UserId, op.ListId, ctx.Cache, ct);
        if (acc is null) return Result(op.OpId, OpStatus.NotFound, "not_found");
        await index.SetFavouriteAsync(ctx.User.UserId, op.ListId, fav.Value, ct); // per-user, naturally idempotent
        return Result(op.OpId, OpStatus.Applied, null, acc.Meta.Version);
    }

    private static OperationResultDto Replay(string opId, OpRecord rec) =>
        rec.Status == OpStatus.Applied ? Result(opId, OpStatus.Duplicate, null, rec.Version) : Result(opId, rec.Status, rec.Code, rec.Version);

    private async Task ApplyChunkAsync(Context ctx, string listId, List<OperationDto> chunk, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            var p = await lists.LoadAsync(listId, ct);
            if (p.Meta is null || p.Meta.IsDeleted)
            {
                foreach (var op in chunk) ctx.Results[op.OpId] = Result(op.OpId, OpStatus.NotFound, "not_found");
                return;
            }
            var role = await access.ResolveRoleAsync(ctx.User.UserId, p.Meta, p.Members.GetValueOrDefault(ctx.User.UserId), ctx.Cache, ct);
            if (role is null)
            {
                // Existence is not revealed to non-members.
                foreach (var op in chunk) ctx.Results[op.OpId] = Result(op.OpId, OpStatus.NotFound, "not_found");
                return;
            }

            var records = await lists.GetOpRecordsAsync(listId, [.. chunk.Select(o => o.OpId)], ct);
            var now = clock.GetUtcNow();
            var newVersion = p.Meta.Version + 1;
            var changed = new Dictionary<string, TableEntity>();
            var opRows = new List<TableEntity>();
            var pending = new Dictionary<string, OperationResultDto>();
            var counts = new NotifyCounts();
            var applied = false;
            var deleted = false;

            foreach (var op in chunk)
            {
                if (records.TryGetValue(op.OpId, out var rec)) { pending[op.OpId] = Replay(op.OpId, rec); continue; }
                string status;
                string? code = null;
                try
                {
                    status = Apply(ctx, op, p, role, newVersion, now, changed, counts, ref deleted);
                }
                catch (OpRejectedException ex)
                {
                    status = ex.Code == "forbidden" ? OpStatus.Forbidden : OpStatus.Rejected;
                    code = ex.Code;
                }
                if (status == OpStatus.Applied) applied = true;
                if (status is OpStatus.Rejected or OpStatus.Forbidden or OpStatus.NotFound) ctx.ForceFull.Add(listId);
                var version = status == OpStatus.Applied ? newVersion : p.Meta.Version;
                opRows.Add(new OpRecord(op.OpId, status, code, version, now).ToTable(listId, ctx.User.UserId));
                pending[op.OpId] = Result(op.OpId, status, code, version);
            }

            if (opRows.Count == 0)
            {
                foreach (var (k, v) in pending) ctx.Results[k] = v;
                return;
            }

            var scheduleCleanup = false;
            if (applied)
            {
                p.Meta.Version = newVersion;
                p.Meta.UpdatedAt = now;
                // At most once a day per active list: schedule removal of tombstones/OP records past retention.
                if (p.Meta.LastCleanupAt is null || now - p.Meta.LastCleanupAt > TimeSpan.FromDays(1))
                {
                    p.Meta.LastCleanupAt = now;
                    scheduleCleanup = true;
                }
            }
            var actions = new List<TableTransactionAction> { new(TableTransactionActionType.UpdateReplace, p.Meta.ToTable(), p.Meta.ETag) };
            actions.AddRange(changed.Values.Select(e => new TableTransactionAction(TableTransactionActionType.UpsertReplace, e)));
            actions.AddRange(opRows.Select(e => new TableTransactionAction(TableTransactionActionType.Add, e)));
            var enqueue = applied && !deleted && AddNotification(p, ctx.User.UserId, counts, now, actions);

            try
            {
                await lists.SubmitAsync(actions, ct);
            }
            catch (ConcurrencyException) when (attempt < ListWriter.MaxAttempts)
            {
                await ListWriter.Backoff(attempt, ct);
                continue;
            }
            catch (ConcurrencyException)
            {
                // Transient: the client retries the whole request; already applied operations replay as duplicates.
                logger.LogWarning("Sync chunk for list {ListId} gave up after {Attempts} attempts", listId, attempt);
                throw Busy();
            }

            foreach (var (k, v) in pending) ctx.Results[k] = v;
            if (enqueue) await EnqueueListNotificationAsync(listId, ct);
            if (deleted) await AfterListDeletedAsync(ctx.User.UserId, p.Meta, ct);
            else if (scheduleCleanup) await ScheduleCleanupAsync(listId, ctx.Limits, ct);
            return;
        }
    }

    /// <summary>Applies one operation to the in-memory partition. Returns the status or throws <see cref="OpRejectedException"/>.</summary>
    private static string Apply(Context ctx, OperationDto op, ListPartition p, string role, long version, DateTimeOffset now,
        Dictionary<string, TableEntity> changed, NotifyCounts counts, ref bool deleted)
    {
        var meta = p.Meta!;
        var payload = op.Payload;
        if (deleted) return OpStatus.NotFound;
        switch (op.Type)
        {
            case "list.update":
            {
                RequireRole(role, Roles.Editor);
                if (Payload.Str(payload, "name") is { } name) meta.Name = Payload.RequireText(name, 60);
                if (Payload.Str(payload, "colour") is { } colour) meta.Colour = Payload.Colour(colour);
                if (Payload.Str(payload, "icon") is { } icon) meta.Icon = Payload.Icon(icon);
                if (Payload.Str(payload, "currency") is { } currency) meta.Currency = Payload.Currency(currency);
                if (Payload.Bool(payload, "isArchived") is { } archived) meta.IsArchived = archived;
                counts.Changed++;
                return OpStatus.Applied;
            }
            case "list.delete":
            {
                RequireRole(role, Roles.Owner);
                meta.IsDeleted = true;
                meta.DeletedAt = now;
                deleted = true;
                return OpStatus.Applied;
            }
            case "item.create":
            {
                RequireRole(role, Roles.Editor);
                if (p.Items.TryGetValue(op.EntityId, out var existing))
                    return existing.IsDeleted ? throw new OpRejectedException("deleted") : OpStatus.Duplicate;
                if (p.Items.Values.Count(i => !i.IsDeleted) >= ctx.Limits.ItemsPerList) throw new OpRejectedException("limit_reached");
                var name = Payload.RequireText(Payload.Str(payload, "name"), 80);
                var purchased = Payload.Bool(payload, "isPurchased") == true;
                var item = new ListItem
                {
                    ItemId = op.EntityId,
                    Name = name,
                    NormalizedName = TextNormalizer.NormalizeName(name),
                    QuantityMilli = Payload.Quantity(Payload.Long(payload, "quantityMilli") ?? 1000),
                    Unit = Payload.Unit(Payload.Str(payload, "unit") ?? "pcs"),
                    CategoryId = Payload.Category(Payload.Str(payload, "categoryId") ?? "other"),
                    Note = Payload.RequireText(Payload.Str(payload, "note") ?? "", 300, allowEmpty: true),
                    Priority = Payload.Long(payload, "priority") == 1 ? 1 : 0,
                    EstimatedPriceMinor = Payload.Price(Payload.Long(payload, "estimatedPriceMinor")),
                    IsPurchased = purchased,
                    PurchasedBy = purchased ? ctx.User.UserId : null,
                    PurchasedAt = purchased ? now : null,
                    CreatedBy = ctx.User.UserId,
                    CreatedAt = now,
                    UpdatedAt = now,
                    SortOrder = Payload.Long(payload, "sortOrder") ?? now.ToUnixTimeMilliseconds(),
                    Version = version,
                };
                p.Items[item.ItemId] = item;
                changed[Keys.Item(item.ItemId)] = item.ToTable(meta.ListId);
                counts.Added++;
                return OpStatus.Applied;
            }
            case "item.update":
            {
                RequireRole(role, Roles.Editor);
                if (!p.Items.TryGetValue(op.EntityId, out var item) || item.IsDeleted) return OpStatus.NotFound;
                // Field-level merge: only fields present in the payload change (last committed writer wins per field).
                if (Payload.Str(payload, "name") is { } name)
                {
                    item.Name = Payload.RequireText(name, 80);
                    item.NormalizedName = TextNormalizer.NormalizeName(item.Name);
                }
                if (Payload.Has(payload, "quantityMilli")) item.QuantityMilli = Payload.Quantity(Payload.Long(payload, "quantityMilli"));
                if (Payload.Str(payload, "unit") is { } unit) item.Unit = Payload.Unit(unit);
                if (Payload.Str(payload, "categoryId") is { } cat) item.CategoryId = Payload.Category(cat);
                if (Payload.Str(payload, "note") is { } note) item.Note = Payload.RequireText(note, 300, allowEmpty: true);
                if (Payload.Long(payload, "priority") is { } prio) item.Priority = prio == 1 ? 1 : 0;
                if (Payload.IsNull(payload, "estimatedPriceMinor")) item.EstimatedPriceMinor = null;
                else if (Payload.Has(payload, "estimatedPriceMinor")) item.EstimatedPriceMinor = Payload.Price(Payload.Long(payload, "estimatedPriceMinor"));
                if (Payload.Long(payload, "sortOrder") is { } sort) item.SortOrder = sort;
                if (Payload.Bool(payload, "isPurchased") is { } purchased && purchased != item.IsPurchased)
                {
                    item.IsPurchased = purchased;
                    item.PurchasedBy = purchased ? ctx.User.UserId : null;
                    item.PurchasedAt = purchased ? now : null;
                }
                item.UpdatedAt = now;
                item.Version = version;
                changed[Keys.Item(item.ItemId)] = item.ToTable(meta.ListId);
                counts.Changed++;
                return OpStatus.Applied;
            }
            case "item.delete":
            {
                RequireRole(role, Roles.Editor);
                if (!p.Items.TryGetValue(op.EntityId, out var item) || item.IsDeleted) return OpStatus.Applied; // already gone
                Tombstone(item, now, version);
                changed[Keys.Item(item.ItemId)] = item.ToTable(meta.ListId);
                counts.Changed++;
                return OpStatus.Applied;
            }
            default:
                throw new OpRejectedException("validation_failed");
        }
    }

    private static void RequireRole(string role, string minimum)
    {
        if (Roles.Rank(role) < Roles.Rank(minimum)) throw new OpRejectedException("forbidden");
    }

    private static void Tombstone(ListItem item, DateTimeOffset now, long version)
    {
        item.IsDeleted = true;
        item.DeletedAt = now;
        item.UpdatedAt = now;
        item.Version = version;
        // Content is removed from tombstones; only what delta sync needs is kept.
        item.Note = "";
        item.EstimatedPriceMinor = null;
    }

    /// <summary>
    /// Completes a shopping trip: records the trip and product history, then removes (or resets) the
    /// purchased items. Item changes are committed in transactions of ≤ 90 items; the OP record is written
    /// with the last one, so an interrupted completion is resumed by the client's retry.
    /// </summary>
    private async Task<OperationResultDto> CompleteAsync(Context ctx, OperationDto op, CancellationToken ct)
    {
        var listId = op.ListId;
        var tripId = Payload.Str(op.Payload, "tripId");
        var mode = Payload.Str(op.Payload, "mode") ?? "remove";
        if (!Keys.IsValidId(tripId) || mode is not ("remove" or "reset")) return Result(op.OpId, OpStatus.Rejected, "validation_failed");
        var prices = Payload.LongMap(op.Payload, "prices", 300);

        var records = await lists.GetOpRecordsAsync(listId, [op.OpId], ct);
        if (records.TryGetValue(op.OpId, out var rec)) return Replay(op.OpId, rec);

        var p = await lists.LoadAsync(listId, ct);
        if (p.Meta is null || p.Meta.IsDeleted) return Result(op.OpId, OpStatus.NotFound, "not_found");
        var role = await access.ResolveRoleAsync(ctx.User.UserId, p.Meta, p.Members.GetValueOrDefault(ctx.User.UserId), ctx.Cache, ct);
        if (role is null) return Result(op.OpId, OpStatus.NotFound, "not_found");
        if (Roles.Rank(role) < Roles.Rank(Roles.Editor)) { ctx.ForceFull.Add(listId); return Result(op.OpId, OpStatus.Forbidden, "forbidden"); }

        var now = clock.GetUtcNow();
        // Deterministic completion time (client time, clamped) keeps the trip key stable across retries.
        var completedAt = op.ClientTime > now ? now : op.ClientTime;
        var purchased = p.Items.Values.Where(i => !i.IsDeleted && i.IsPurchased).OrderBy(i => i.SortOrder).ToList();
        if (purchased.Count > 0)
        {
            var lines = purchased.Select(i => new HistoryService.TripLine(i, prices.TryGetValue(i.ItemId, out var pr) && pr is >= 0 and <= 1_000_000_000 ? pr : null)).ToList();
            await history.SaveTripAsync(p.Meta, tripId!, completedAt, ctx.User.UserId, lines, ct);
            await history.RecordPurchasesAsync(HistoryService.ProductScope(p.Meta, ctx.User.UserId), tripId!, completedAt, p.Meta.Currency, lines, ctx.Limits.ProductHistorySize, ct);
        }

        var targets = purchased.Select(i => i.ItemId).ToHashSet();
        for (var attempt = 1; ; )
        {
            var remaining = p.Items.Values.Where(i => targets.Contains(i.ItemId) && !i.IsDeleted && i.IsPurchased).ToList();
            var batch = remaining.Take(ItemsPerTransaction).ToList();
            var last = remaining.Count <= ItemsPerTransaction;
            var version = p.Meta!.Version + 1;
            var actions = new List<TableTransactionAction>();
            foreach (var item in batch)
            {
                if (mode == "reset")
                {
                    item.IsPurchased = false;
                    item.PurchasedAt = null;
                    item.PurchasedBy = null;
                    item.UpdatedAt = now;
                    item.Version = version;
                }
                else Tombstone(item, now, version);
                actions.Add(new(TableTransactionActionType.UpsertReplace, item.ToTable(listId)));
            }
            p.Meta.Version = version;
            p.Meta.UpdatedAt = now;
            actions.Insert(0, new(TableTransactionActionType.UpdateReplace, p.Meta.ToTable(), p.Meta.ETag));
            var enqueue = false;
            if (last)
            {
                actions.Add(new(TableTransactionActionType.Add, new OpRecord(op.OpId, OpStatus.Applied, null, version, now).ToTable(listId, ctx.User.UserId)));
                if (purchased.Count > 0) enqueue = AddNotification(p, ctx.User.UserId, new NotifyCounts { Trips = 1 }, now, actions);
            }
            try
            {
                await lists.SubmitAsync(actions, ct);
            }
            catch (ConcurrencyException) when (attempt < ListWriter.MaxAttempts)
            {
                await ListWriter.Backoff(attempt++, ct);
                var again = await lists.GetOpRecordsAsync(listId, [op.OpId], ct);
                if (again.TryGetValue(op.OpId, out var r)) return Replay(op.OpId, r);
                p = await lists.LoadAsync(listId, ct);
                if (p.Meta is null || p.Meta.IsDeleted) return Result(op.OpId, OpStatus.NotFound, "not_found");
                continue;
            }
            catch (ConcurrencyException)
            {
                throw Busy();
            }
            if (last)
            {
                if (enqueue) await EnqueueListNotificationAsync(listId, ct);
                return Result(op.OpId, OpStatus.Applied, null, version);
            }
            attempt = 1;
            p = await lists.LoadAsync(listId, ct); // fresh ETag for the next batch
            if (p.Meta is null || p.Meta.IsDeleted) return Result(op.OpId, OpStatus.NotFound, "not_found");
        }
    }

    // ------------------------------------------------------------------ notifications outbox

    /// <summary>
    /// Merges activity into the list's NOTIFY row inside the same transaction. Returns true when a queue
    /// message should be sent after commit (new outbox, or an old one whose message was apparently lost).
    /// </summary>
    private bool AddNotification(ListPartition p, string actorId, NotifyCounts counts, DateTimeOffset now, List<TableTransactionAction> actions)
    {
        if (pushOptions.Value.Mode == "Disabled") return false;
        if (counts.Added + counts.Changed + counts.Trips == 0) return false;
        if (p.Members.Count <= 1 && p.Meta!.HouseholdId is null) return false; // nobody else to notify
        var isNew = p.Notify is null;
        var outbox = p.Notify ?? new NotifyOutbox { PendingSince = now };
        if (!outbox.Counts.TryGetValue(actorId, out var c))
        {
            if (outbox.Counts.Count >= 20) return false; // bounded row size
            outbox.Counts[actorId] = c = new NotifyCounts();
        }
        c.Added += counts.Added;
        c.Changed += counts.Changed;
        c.Trips += counts.Trips;
        var window = TimeSpan.FromSeconds(Math.Max(5, pushOptions.Value.AggregationSeconds));
        var enqueue = isNew || outbox.LastEnqueuedAt is null || now - outbox.LastEnqueuedAt > window * 5;
        if (enqueue) outbox.LastEnqueuedAt = now;
        actions.Add(isNew
            ? new TableTransactionAction(TableTransactionActionType.Add, outbox.ToTable(p.Meta!.ListId))
            : new TableTransactionAction(TableTransactionActionType.UpdateReplace, outbox.ToTable(p.Meta!.ListId), outbox.ETag));
        return enqueue;
    }

    private Task EnqueueListNotificationAsync(string listId, CancellationToken ct) =>
        notifications.EnqueueAsync(new NotificationMessage("list", listId, null, null, null, null, null),
            TimeSpan.FromSeconds(Math.Max(5, pushOptions.Value.AggregationSeconds)), ct);

    private async Task AfterListDeletedAsync(string userId, ListMeta meta, CancellationToken ct)
    {
        try
        {
            await index.RemoveUserListAsync(userId, meta.ListId, ct);
            if (meta.HouseholdId is not null) await households.RemoveListAsync(meta.HouseholdId, meta.ListId, ct);
            // Other members' index rows are repaired lazily (they receive "gone"); the partition is purged later.
            await maintenance.ScheduleAsync(clock.GetUtcNow().AddDays(7), "purge-list", meta.ListId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Post-delete bookkeeping failed for list {ListId}", meta.ListId);
        }
    }

    private async Task ScheduleCleanupAsync(string listId, Limits limits, CancellationToken ct)
    {
        try
        {
            var days = Math.Max(limits.ChangeRetentionDays, limits.IdempotencyRetentionDays) + 1;
            await maintenance.ScheduleAsync(clock.GetUtcNow().AddDays(days), "cleanup-list", listId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not schedule cleanup for list {ListId}", listId);
        }
    }

    // ------------------------------------------------------------------ changes

    private async Task<List<ListChangesDto>> BuildChangesAsync(Context ctx, List<KnownListDto> known, bool discover, CancellationToken ct)
    {
        var wanted = new Dictionary<string, long>();
        foreach (var k in known)
            if (Keys.IsValidId(k.ListId)) wanted[k.ListId] = Math.Max(0, k.SinceVersion);
        foreach (var t in ctx.Touched) wanted.TryAdd(t, 0);
        foreach (var f in ctx.ForceFull) wanted[f] = 0;
        var knownIds = wanted.Keys.ToHashSet();

        var userLists = (await index.GetUserListsAsync(ctx.User.UserId, ct)).ToDictionary(u => u.RowKey);
        if (discover)
        {
            foreach (var id in userLists.Keys) wanted.TryAdd(id, 0);
            foreach (var uh in await index.GetUserHouseholdsAsync(ctx.User.UserId, ct))
            {
                var h = await access.GetHouseholdAsync(uh.HouseholdId, ctx.Cache, ct);
                if (h is null || !h.Members.ContainsKey(ctx.User.UserId))
                {
                    await index.RemoveUserHouseholdAsync(ctx.User.UserId, uh.HouseholdId, ct); // stale index entry
                    continue;
                }
                foreach (var id in h.ListIds) wanted.TryAdd(id, 0);
            }
        }

        var results = new System.Collections.Concurrent.ConcurrentBag<ListChangesDto>();
        await Parallel.ForEachAsync(wanted, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = ct }, async (entry, token) =>
        {
            var (listId, since) = entry;
            userLists.TryGetValue(listId, out var indexRow);
            var change = await BuildListChangeAsync(ctx.User, listId, since, indexRow?.IsFavourite ?? false, ctx.Cache, token);
            if (change.Status == ChangeStatus.Gone)
            {
                if (indexRow is not null) await index.RemoveUserListAsync(ctx.User.UserId, listId, token); // repair
                if (!knownIds.Contains(listId)) return; // never reveal anything about lists the client did not know
            }
            else if (discover && indexRow is null && change.Meta?.HouseholdId is null)
            {
                await index.UpsertUserListAsync(ctx.User.UserId, listId, token); // repair missing index entry
            }
            results.Add(change);
        });
        return [.. results];
    }

    /// <summary>Computes the change set of one list for the caller (also used by GET lists/{id}/changes).</summary>
    public async Task<ListChangesDto> BuildListChangeAsync(CurrentUser user, string listId, long since, bool isFavourite, AccessCache? cache, CancellationToken ct)
    {
        var (meta, member) = await lists.LoadAccessAsync(listId, user.UserId, ct);
        var role = await access.ResolveRoleAsync(user.UserId, meta, member, cache, ct);
        if (role is null || meta is null) return new ListChangesDto(listId, ChangeStatus.Gone, 0, null, null, null);
        var metaDto = ToMetaDto(meta, role, isFavourite);
        if (since == meta.Version) return new ListChangesDto(listId, ChangeStatus.Unchanged, meta.Version, metaDto, null, null);

        var full = since <= 0 || since > meta.Version || since < meta.PurgedThroughVersion;
        var (items, members) = await lists.LoadChangesAsync(listId, full ? 0 : since, ct);
        var memberDtos = await access.BuildMembersAsync(meta, members, cache, ct);
        return new ListChangesDto(listId, full ? ChangeStatus.Full : ChangeStatus.Delta, meta.Version, metaDto, [.. items.Select(ToItemDto)], memberDtos);
    }

    public static ListMetaDto ToMetaDto(ListMeta m, string role, bool isFavourite) => new(
        m.ListId, m.Name, m.Colour, m.Icon, m.HouseholdId, m.OwnerId, m.Currency, m.IsArchived, isFavourite, m.CreatedAt, m.UpdatedAt, m.Version, role);

    public static ItemDto ToItemDto(ListItem i) => new(
        i.ItemId, i.Name, i.QuantityMilli, i.Unit, i.CategoryId, i.Note, i.Priority, i.EstimatedPriceMinor, i.IsPurchased,
        string.IsNullOrEmpty(i.CreatedBy) ? null : i.CreatedBy, i.PurchasedBy, i.CreatedAt, i.UpdatedAt, i.PurchasedAt, i.Version, i.IsDeleted, i.SortOrder);
}
