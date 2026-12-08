using Azure;
using Azure.Data.Tables;

namespace ShoppingList.Api.Storage;

/// <summary>Base for typed entities. All timestamps are UTC; every entity carries a schema version for migrations.</summary>
public abstract class EntityBase : ITableEntity
{
    public string PartitionKey { get; set; } = "";
    public string RowKey { get; set; } = "";
    public DateTimeOffset? Timestamp { get; set; }
    public ETag ETag { get; set; }
    public int SchemaVersion { get; set; } = 1;
}

/// <summary>Users: PK = UserId, RK = "PROFILE". Authoritative user record.</summary>
public sealed class UserEntity : EntityBase
{
    public string UserId { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Email { get; set; } = "";
    public string EmailHash { get; set; } = "";
    public bool EmailVerified { get; set; }
    public string? PreferredLanguage { get; set; }
    /// <summary>User | SystemAdmin</summary>
    public string Role { get; set; } = "User";
    /// <summary>Active | PendingApproval | Disabled | Deleting</summary>
    public string Status { get; set; } = "Active";
    public DateTimeOffset RegistrationDate { get; set; }
    public DateTimeOffset? LastLoginDate { get; set; }
    /// <summary>Key of the identity mapping row (needed to remove it on account deletion).</summary>
    public string IdentityKey { get; set; } = "";
}

/// <summary>
/// UserIdentities: PK = "{provider}:{sha256(provider:subject)}" (one partition per identity, no hot partition),
/// RK = "ID". Also email index rows: PK = "email:{hash}". Inserted with AddEntity so a mapping can never be
/// duplicated or silently reassigned.
/// </summary>
public sealed class IdentityEntity : EntityBase
{
    public string UserId { get; set; } = "";
    public string Provider { get; set; } = "";
    public string ProviderSubjectHash { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Sessions: PK = UserId, RK = SessionId. Refresh tokens are stored only as SHA-256 hashes.</summary>
public sealed class SessionEntity : EntityBase
{
    public string SecretHash { get; set; } = "";
    public string? PreviousSecretHash { get; set; }
    public DateTimeOffset RotatedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset LastUsedAt { get; set; }
    public string? Device { get; set; }
}

/// <summary>UserLists: PK = UserId, RK = ListId. Non-authoritative lookup index (discovery + per-user favourite flag).</summary>
public sealed class UserListEntity : EntityBase
{
    public string ListId { get; set; } = "";
    public bool IsFavourite { get; set; }
    public DateTimeOffset AddedAt { get; set; }
}

/// <summary>UserHouseholds: PK = UserId, RK = HouseholdId. Non-authoritative lookup index.</summary>
public sealed class UserHouseholdEntity : EntityBase
{
    public string HouseholdId { get; set; } = "";
    public string HouseholdName { get; set; } = "";
    public string MembershipRole { get; set; } = "member";
    public DateTimeOffset JoinedAt { get; set; }
}

/// <summary>AllowedUsers: PK = "ALLOWLIST", RK = sha256(normalized email).</summary>
public sealed class AllowedUserEntity : EntityBase
{
    public string Email { get; set; } = "";
    public DateTimeOffset AddedAt { get; set; }
    public string AddedBy { get; set; } = "";
    public bool Enabled { get; set; } = true;
    /// <summary>SHA-256 of the one-time passkey setup secret issued by an administrator (null when none is open).</summary>
    public string? PasskeySetupHash { get; set; }
    public DateTimeOffset? PasskeySetupExpiresAt { get; set; }
}

/// <summary>
/// Users: PK = UserId, RK = "PASSKEY:{sha256(credentialId)}". Authoritative passkey credential, stored in the
/// owner's partition so sign-in is a point read by (userHandle, credential id) and account deletion finds it.
/// </summary>
public sealed class PasskeyEntity : EntityBase
{
    /// <summary>Credential id (base64url).</summary>
    public string CredentialId { get; set; } = "";
    /// <summary>COSE public key (base64url).</summary>
    public string PublicKey { get; set; } = "";
    public long SignCount { get; set; }
    /// <summary>User-visible label (e.g. the device it was created on).</summary>
    public string? Name { get; set; }
    public string? AaGuid { get; set; }
    /// <summary>Comma-separated authenticator transports reported at registration.</summary>
    public string? Transports { get; set; }
    public bool BackupEligible { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? LastUsedAt { get; set; }
}

/// <summary>
/// Sessions: PK = "WEBAUTHN", RK = ChallengeId. One-time WebAuthn ceremony state (the options sent to the
/// browser); deleted when used, expired rows are purged by maintenance.
/// </summary>
public sealed class WebAuthnChallengeEntity : EntityBase
{
    /// <summary>signin | register | add</summary>
    public string Purpose { get; set; } = "";
    public string Origin { get; set; } = "";
    public string OptionsJson { get; set; } = "";
    public string? UserId { get; set; }
    /// <summary>For "register": the allowlist entry (email hash) whose setup link is being redeemed.</summary>
    public string? SetupId { get; set; }
    /// <summary>The setup secret hash seen when the ceremony began; redeeming requires it to be unchanged (single use).</summary>
    public string? SetupHash { get; set; }
    public string? DisplayName { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}

/// <summary>Configuration: PK = "SYSTEM", RK = key. Application configuration only — never secrets.</summary>
public sealed class ConfigEntity : EntityBase
{
    public string Value { get; set; } = "";
    public DateTimeOffset UpdatedAt { get; set; }
    public string UpdatedBy { get; set; } = "";
}

/// <summary>PushSubscriptions: PK = UserId, RK = DeviceId. Sensitive: endpoint + keys allow sending to the device.</summary>
public sealed class PushSubscriptionEntity : EntityBase
{
    public string Endpoint { get; set; } = "";
    public string P256dh { get; set; } = "";
    public string Auth { get; set; } = "";
    public string Platform { get; set; } = "web";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? LastSuccessfulDeliveryAt { get; set; }
    public bool Enabled { get; set; } = true;
}

/// <summary>
/// Invitations. Main row: PK = sha256(token), RK = "INVITATION" (the raw token is never stored).
/// Index rows (same class, subset of fields): PK = "R:{recipientEmailHash}" or "T:{targetId}", RK = token hash.
/// </summary>
public sealed class InvitationEntity : EntityBase
{
    public string TokenHash { get; set; } = "";
    /// <summary>list | household</summary>
    public string Kind { get; set; } = "list";
    public string TargetId { get; set; } = "";
    public string TargetName { get; set; } = "";
    public string Role { get; set; } = "editor";
    public string CreatedBy { get; set; } = "";
    public string CreatedByName { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public string? RecipientEmail { get; set; }
    public string? RecipientEmailHash { get; set; }
    /// <summary>Pending | Accepting | Accepted | Rejected | Revoked | Expired</summary>
    public string Status { get; set; } = "Pending";
    public string? AcceptedBy { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }
}

/// <summary>UserPreferences: PK = UserId, RK = "PREFERENCES". Categories are a bounded JSON array (≤ 40 entries).</summary>
public sealed class UserPreferencesEntity : EntityBase
{
    public string? PreferredLanguage { get; set; }
    public string? CategoriesJson { get; set; }
}

/// <summary>
/// NotificationPreferences: PK = UserId. RK = "GLOBAL" (flags), "LIST:{listId}" (per-list mute),
/// "DAILY" (delivery counter for the daily cap). One partition query loads everything for a user.
/// </summary>
public sealed class NotificationPreferenceEntity : EntityBase
{
    public bool Enabled { get; set; } = true;
    public bool ItemsAdded { get; set; } = true;
    public bool ListChanged { get; set; }
    public bool TripCompleted { get; set; } = true;
    public bool Invitations { get; set; } = true;
    public bool Household { get; set; } = true;
    public bool Muted { get; set; }
    public string? Day { get; set; }
    public int Count { get; set; }
}

/// <summary>ShoppingHistory: PK = "{listId}:{yyyy}", RK = "{invertedTicks}_{tripId}" (newest first, bounded per year).</summary>
public sealed class ShoppingTripEntity : EntityBase
{
    public string TripId { get; set; } = "";
    public string ListId { get; set; } = "";
    public string ListName { get; set; } = "";
    public DateTimeOffset CompletedAt { get; set; }
    public string? CompletedBy { get; set; }
    public int ItemCount { get; set; }
    public long? TotalMinor { get; set; }
    public string Currency { get; set; } = "EUR";
    /// <summary>Bounded JSON (≤ 300 items, ≤ 60 KB).</summary>
    public string ItemsJson { get; set; } = "[]";
}

/// <summary>ProductHistory: PK = "U:{userId}" or "H:{householdId}", RK = base64url(normalized name).</summary>
public sealed class ProductHistoryEntity : EntityBase
{
    public string Key { get; set; } = "";
    public string ProductName { get; set; } = "";
    public string CategoryId { get; set; } = "other";
    public long LastQuantityMilli { get; set; }
    public string LastUnit { get; set; } = "pcs";
    public int PurchaseCount { get; set; }
    public DateTimeOffset LastPurchasedAt { get; set; }
    public long? LastPriceMinor { get; set; }
    public long? AveragePriceMinor { get; set; }
    public int PriceSamples { get; set; }
    public string? Currency { get; set; }
    public string? PreferredStore { get; set; }
    public string? LastTripId { get; set; }
}

/// <summary>
/// Maintenance (expiry index): PK = due day "yyyyMMdd", RK = "{kind}:{key}". The daily maintenance function
/// reads only partitions that are due — no table scans.
/// </summary>
public sealed class MaintenanceTaskEntity : EntityBase
{
    /// <summary>purge-list | expire-invitation | delete-invitation</summary>
    public string Kind { get; set; } = "";
    public string Key { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}
