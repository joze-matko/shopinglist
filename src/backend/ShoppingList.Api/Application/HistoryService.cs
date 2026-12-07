using Microsoft.Extensions.Logging;
using ShoppingList.Api.Contracts;
using ShoppingList.Api.Infrastructure;
using ShoppingList.Api.Storage;

namespace ShoppingList.Api.Application;

/// <summary>Shopping trips (ShoppingHistory) and product history (ProductHistory).</summary>
public sealed class HistoryService(
    ITripRepository trips,
    IProductHistoryRepository products,
    IMembershipIndexRepository index,
    ListAccessService access,
    TimeProvider clock,
    ILogger<HistoryService> logger)
{
    public sealed record TripLine(ListItem Item, long? PriceMinor);

    /// <summary>Idempotent: the trip key is derived from the operation, so a retry overwrites the same row.</summary>
    public Task SaveTripAsync(ListMeta meta, string tripId, DateTimeOffset completedAt, string userId, IReadOnlyList<TripLine> lines, CancellationToken ct)
    {
        var known = lines.Where(l => l.PriceMinor is not null).Select(l => l.PriceMinor!.Value).ToList();
        var items = lines.Take(300).Select(l => new TripItemDto(l.Item.Name, l.Item.QuantityMilli, l.Item.Unit, l.PriceMinor)).ToList();
        return trips.UpsertAsync(new ShoppingTripEntity
        {
            PartitionKey = Keys.TripPartition(meta.ListId, completedAt),
            RowKey = Keys.TripRow(completedAt, tripId),
            TripId = tripId,
            ListId = meta.ListId,
            ListName = meta.Name,
            CompletedAt = completedAt,
            CompletedBy = userId,
            ItemCount = lines.Count,
            TotalMinor = known.Count > 0 ? known.Sum() : null,
            Currency = meta.Currency,
            ItemsJson = Json.Serialize(items),
        }, ct);
    }

    public static string ProductScope(ListMeta meta, string userId) =>
        meta.HouseholdId is not null ? Keys.ProductScopeHousehold(meta.HouseholdId) : Keys.ProductScopeUser(userId);

    /// <summary>
    /// Updates product statistics for purchased items. Idempotent per trip (LastTripId), bounded to
    /// <paramref name="maxEntries"/> by evicting least recently purchased products. Best effort: a failure
    /// is logged and never fails the shopping operation.
    /// </summary>
    public async Task RecordPurchasesAsync(string scope, string tripId, DateTimeOffset at, string currency, IReadOnlyList<TripLine> lines, int maxEntries, CancellationToken ct)
    {
        for (var attempt = 1; attempt <= 4; attempt++)
        {
            try
            {
                var existing = (await products.ListAsync(scope, ct)).ToDictionary(e => e.RowKey);
                var upserts = new Dictionary<string, ProductHistoryEntity>();
                foreach (var line in lines.Take(300))
                {
                    var normalized = TextNormalizer.NormalizeName(line.Item.Name);
                    if (normalized.Length == 0) continue;
                    var rk = Keys.ProductRow(normalized);
                    if (upserts.ContainsKey(rk)) continue;
                    var e = existing.GetValueOrDefault(rk) ?? new ProductHistoryEntity { RowKey = rk, Key = normalized };
                    if (e.LastTripId == tripId) continue; // already counted (retry)
                    e.ProductName = line.Item.Name;
                    e.CategoryId = line.Item.CategoryId;
                    e.LastQuantityMilli = line.Item.QuantityMilli;
                    e.LastUnit = line.Item.Unit;
                    e.PurchaseCount++;
                    e.LastPurchasedAt = at;
                    e.LastTripId = tripId;
                    if (line.PriceMinor is not null)
                    {
                        e.LastPriceMinor = line.PriceMinor;
                        e.AveragePriceMinor = ((e.AveragePriceMinor ?? 0) * e.PriceSamples + line.PriceMinor.Value) / (e.PriceSamples + 1);
                        e.PriceSamples = Math.Min(e.PriceSamples + 1, 1000);
                        e.Currency = currency;
                    }
                    upserts[rk] = e;
                }
                if (upserts.Count == 0) return;
                var newCount = existing.Count + upserts.Values.Count(u => u.ETag == default);
                var deletes = newCount > maxEntries
                    ? existing.Values.Where(e => !upserts.ContainsKey(e.RowKey)).OrderBy(e => e.LastPurchasedAt).Take(newCount - maxEntries).ToList()
                    : [];
                await products.SaveAsync(scope, [.. upserts.Values], deletes, ct);
                return;
            }
            catch (ConcurrencyException) when (attempt < 4)
            {
                await ListWriter.Backoff(attempt, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Product history update failed for trip {TripId}", tripId);
                return;
            }
        }
    }

    /// <summary>Product history visible to the user: own scope plus all households the user belongs to.</summary>
    public async Task<List<ProductHistoryDto>> GetProductHistoryAsync(string userId, CancellationToken ct)
    {
        var scopes = new List<string> { Keys.ProductScopeUser(userId) };
        foreach (var h in await index.GetUserHouseholdsAsync(userId, ct))
        {
            var household = await access.GetHouseholdAsync(h.HouseholdId, null, ct);
            if (household is not null && household.Members.ContainsKey(userId)) scopes.Add(Keys.ProductScopeHousehold(h.HouseholdId));
        }
        var merged = new Dictionary<string, ProductHistoryDto>();
        foreach (var scope in scopes)
            foreach (var e in await products.ListAsync(scope, ct))
            {
                var dto = new ProductHistoryDto(e.Key, e.ProductName, e.CategoryId, e.LastQuantityMilli, e.LastUnit, e.PurchaseCount, e.LastPurchasedAt, e.LastPriceMinor, e.Currency);
                if (!merged.TryGetValue(e.Key, out var prev)) merged[e.Key] = dto;
                else merged[e.Key] = (dto.LastPurchasedAt > prev.LastPurchasedAt ? dto : prev) with { PurchaseCount = prev.PurchaseCount + dto.PurchaseCount };
            }
        return [.. merged.Values.OrderByDescending(p => p.LastPurchasedAt)];
    }

    public async Task<PageDto<TripDto>> GetTripsAsync(ListMeta meta, string? continuation, CancellationToken ct)
    {
        // Continuation format: "{year}|{storage continuation}". Walks back year by year (bounded to 5 years).
        var year = clock.GetUtcNow().Year;
        string? inner = null;
        if (!string.IsNullOrEmpty(continuation))
        {
            var parts = continuation.Split('|', 2);
            if (parts.Length != 2 || !int.TryParse(parts[0], out year) || year < 2000 || year > 3000) throw ApiException.BadRequest();
            inner = parts[1].Length == 0 ? null : parts[1];
        }
        var minYear = Math.Max(meta.CreatedAt.Year, clock.GetUtcNow().Year - 5);
        var result = new List<TripDto>();
        while (year >= minYear && result.Count < 20)
        {
            var (items, next) = await trips.ListAsync(meta.ListId, year, inner, 20 - result.Count, ct);
            result.AddRange(items.Select(ToDto));
            if (next is not null) return new(result, $"{year}|{next}");
            year--;
            inner = null;
        }
        return new(result, year >= minYear ? $"{year}|" : null);
    }

    private static TripDto ToDto(ShoppingTripEntity e) => new(
        e.TripId, e.ListId, e.ListName, e.CompletedAt, e.CompletedBy, null, e.ItemCount, e.TotalMinor, e.Currency,
        Json.Deserialize<List<TripItemDto>>(e.ItemsJson) ?? []);
}
