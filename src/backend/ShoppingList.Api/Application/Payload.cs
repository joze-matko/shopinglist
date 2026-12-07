using System.Text.Json;
using System.Text.RegularExpressions;

namespace ShoppingList.Api.Application;

/// <summary>Raised while applying a single sync operation; becomes a per-operation "rejected" result.</summary>
public sealed class OpRejectedException(string code) : Exception(code)
{
    public string Code { get; } = code;
}

/// <summary>Strict, allocation-light accessors for untrusted operation payloads.</summary>
public static partial class Payload
{
    public static bool Has(JsonElement p, string name) => p.ValueKind == JsonValueKind.Object && p.TryGetProperty(name, out _);

    public static bool IsNull(JsonElement p, string name) =>
        p.ValueKind == JsonValueKind.Object && p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Null;

    public static string? Str(JsonElement p, string name) =>
        p.ValueKind == JsonValueKind.Object && p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public static bool? Bool(JsonElement p, string name) =>
        p.ValueKind == JsonValueKind.Object && p.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;

    public static long? Long(JsonElement p, string name)
    {
        if (p.ValueKind != JsonValueKind.Object || !p.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Number) return null;
        if (v.TryGetInt64(out var l)) return l;
        return v.TryGetDouble(out var d) && double.IsFinite(d) && Math.Abs(d) < 9e15 ? (long)Math.Round(d) : null;
    }

    public static Dictionary<string, long> LongMap(JsonElement p, string name, int max)
    {
        var map = new Dictionary<string, long>();
        if (p.ValueKind != JsonValueKind.Object || !p.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Object) return map;
        foreach (var prop in v.EnumerateObject())
        {
            if (map.Count >= max) break;
            if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetInt64(out var l)) map[prop.Name] = l;
        }
        return map;
    }

    // ---- validation helpers (throw OpRejectedException) ----
    public static readonly HashSet<string> Units = ["pcs", "kg", "g", "l", "ml", "pack", "bottle", "can", "box", "bunch"];

    public static string RequireText(string? value, int max, bool allowEmpty = false)
    {
        var s = Infrastructure.TextNormalizer.Clean(value, max + 1);
        if (s.Length > max || (!allowEmpty && s.Length == 0)) throw new OpRejectedException("validation_failed");
        return s;
    }

    public static string Colour(string? v) => v is not null && ColourRegex().IsMatch(v) ? v : throw new OpRejectedException("validation_failed");
    public static string Icon(string? v) => v is not null && IconRegex().IsMatch(v) ? v : throw new OpRejectedException("validation_failed");
    public static string Currency(string? v) => v is not null && CurrencyRegex().IsMatch(v) ? v : throw new OpRejectedException("validation_failed");
    public static string Category(string? v) => v is not null && v.Length <= 40 && Storage.Keys.IsValidId(v) ? v : throw new OpRejectedException("validation_failed");
    public static string Unit(string? v) => v is not null && Units.Contains(v) ? v : throw new OpRejectedException("validation_failed");

    public static long Quantity(long? v) => v is >= 1 and <= 1_000_000_000 ? v.Value : throw new OpRejectedException("validation_failed");
    public static long? Price(long? v) => v is null or (>= 0 and <= 1_000_000_000) ? v : throw new OpRejectedException("validation_failed");

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")] private static partial Regex ColourRegex();
    [GeneratedRegex("^[a-z0-9-]{1,32}$")] private static partial Regex IconRegex();
    [GeneratedRegex("^[A-Z]{3}$")] private static partial Regex CurrencyRegex();
}
