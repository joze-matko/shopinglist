using System.Text;
using ShoppingList.Api.Infrastructure;

namespace ShoppingList.Api.Storage;

/// <summary>
/// Key conventions. Table keys may not contain '/', '\', '#', '?' or control characters, so ':' is used
/// as separator. Prefix ranges are queried with [prefix, prefix-with-last-char+1).
/// </summary>
public static class Keys
{
    public const string Meta = "META";
    public const string Notify = "NOTIFY";
    public const string ItemPrefix = "ITEM:";
    public const string MemberPrefix = "MEMBER:";
    public const string OpPrefix = "OP:";
    public const string ListPrefix = "LIST:";
    public const string Profile = "PROFILE";
    public const string Preferences = "PREFERENCES";
    public const string Global = "GLOBAL";
    public const string Daily = "DAILY";
    public const string SystemPartition = "SYSTEM";
    public const string AllowlistPartition = "ALLOWLIST";
    public const string InvitationRow = "INVITATION";
    /// <summary>Users partition rows holding a user's passkey credentials (RK = prefix + SHA-256 of the credential id).</summary>
    public const string PasskeyPrefix = "PASSKEY:";
    /// <summary>Sessions-table partition for short-lived, one-time WebAuthn challenges.</summary>
    public const string WebAuthnChallengePartition = "WEBAUTHN";

    public static string Item(string itemId) => ItemPrefix + itemId;
    public static string Member(string userId) => MemberPrefix + userId;
    public static string Op(string opId) => OpPrefix + opId;
    public static string Passkey(string credentialIdHash) => PasskeyPrefix + credentialIdHash;
    public static string List(string listId) => ListPrefix + listId;

    /// <summary>Upper bound for a prefix range query (prefix with its last character incremented).</summary>
    public static string PrefixEnd(string prefix) => prefix[..^1] + (char)(prefix[^1] + 1);

    public static string Identity(string provider, string subject) => $"{provider}:{Hashing.Sha256Hex(provider + ":" + subject)}";
    public static string EmailIndex(string email) => "email:" + Hashing.EmailHash(email);

    public static string InvitationRecipient(string emailHash) => "R:" + emailHash;
    public static string InvitationTarget(string targetId) => "T:" + targetId;

    public static string ProductScopeUser(string userId) => "U:" + userId;
    public static string ProductScopeHousehold(string householdId) => "H:" + householdId;
    public static string ProductRow(string normalizedName) => Hashing.Base64Url(Encoding.UTF8.GetBytes(normalizedName));

    /// <summary>Time-partitioned history: one partition per list and year keeps partitions bounded.</summary>
    public static string TripPartition(string listId, DateTimeOffset completedAt) => $"{listId}:{completedAt.UtcDateTime:yyyy}";

    /// <summary>Newest first: inverted ticks sort descending.</summary>
    public static string TripRow(DateTimeOffset completedAt, string tripId) => $"{DateTimeOffset.MaxValue.UtcTicks - completedAt.UtcTicks:D19}_{tripId}";

    public static string MaintenanceDay(DateTimeOffset day) => day.UtcDateTime.ToString("yyyyMMdd");

    /// <summary>Validates client-supplied identifiers (GUIDs or short safe tokens) before using them in keys.</summary>
    public static bool IsValidId(string? id) =>
        !string.IsNullOrEmpty(id) && id.Length <= 64 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    public static string RequireId(string? id, string name = "id") =>
        IsValidId(id) ? id! : throw ApiException.BadRequest("validation_failed", $"Invalid {name}.");

    /// <summary>Escapes a value for an OData filter string literal.</summary>
    public static string Q(string value) => "'" + value.Replace("'", "''") + "'";
}
