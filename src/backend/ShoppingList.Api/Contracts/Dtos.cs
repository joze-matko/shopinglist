using System.Text.Json;

namespace ShoppingList.Api.Contracts;

// Wire contracts (camelCase JSON). Keep aligned with src/frontend/src/sync/contracts.ts and endpoints.ts.
// Azure SDK types never appear here.

public sealed record ErrorDto(string Code, string? Message, string? CorrelationId);

// ---------- Auth ----------
public sealed record GoogleSignInRequest(string IdToken, string? InvitationToken);
public sealed record DevSignInRequest(string Email, string DisplayName);
public sealed record AccountDto(string UserId, string DisplayName, string Email, bool IsAdmin, string? PreferredLanguage);
public sealed record SessionDto(string AccessToken, int ExpiresIn, AccountDto User);
public sealed record MeDto(string UserId, string DisplayName, string Email, bool IsAdmin, string? PreferredLanguage, DateTimeOffset RegistrationDate);

// ---------- Passkeys ----------
/// <summary>WebAuthn options for navigator.credentials.create/get, plus the one-time id of the stored ceremony.</summary>
public sealed record PasskeyOptionsDto(string ChallengeId, JsonElement Options);
/// <summary>Completes a ceremony. Credential is the browser's PublicKeyCredential as JSON (base64url fields).</summary>
public sealed record PasskeyCompleteRequest(string? ChallengeId, JsonElement Credential, string? DeviceName);
public sealed record PasskeySetupRequest(string? Token, string? DisplayName);
public sealed record PasskeySetupInfoDto(string Email);
public sealed record PasskeySetupLinkDto(string Token, string Email, DateTimeOffset ExpiresAt);
public sealed record PasskeyDto(string Id, string? Name, DateTimeOffset CreatedAt, DateTimeOffset? LastUsedAt, bool Synced);

// ---------- Sync ----------
public sealed record OperationDto(string OpId, string ListId, string Type, string EntityId, long BaseVersion, DateTimeOffset ClientTime, JsonElement Payload);
public sealed record KnownListDto(string ListId, long SinceVersion);
public sealed record SyncRequestDto(string DeviceId, List<OperationDto>? Operations, List<KnownListDto>? Lists, bool Discover);
public sealed record OperationResultDto(string OpId, string Status, string? Code, long? Version);

public sealed record ListMetaDto(
    string Id, string Name, string Colour, string Icon, string? HouseholdId, string OwnerId, string Currency, bool IsArchived,
    bool IsFavourite, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, long Version, string Role);

public sealed record ItemDto(
    string Id, string Name, long QuantityMilli, string Unit, string CategoryId, string Note, int Priority, long? EstimatedPriceMinor,
    bool IsPurchased, string? CreatedBy, string? PurchasedBy, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, DateTimeOffset? PurchasedAt,
    long Version, bool IsDeleted, long SortOrder);

public sealed record MemberDto(string UserId, string DisplayName, string Role, string Source);

public sealed record ListChangesDto(string ListId, string Status, long Version, ListMetaDto? Meta, List<ItemDto>? Items, List<MemberDto>? Members);

public sealed record SyncResponseDto(List<OperationResultDto> Results, List<ListChangesDto> Lists, DateTimeOffset ServerTime);

public static class OpStatus
{
    public const string Applied = "applied";
    public const string Duplicate = "duplicate";
    public const string Rejected = "rejected";
    public const string Forbidden = "forbidden";
    public const string NotFound = "not_found";
    public const string Expired = "expired";
}

public static class ChangeStatus
{
    public const string Unchanged = "unchanged";
    public const string Delta = "delta";
    public const string Full = "full";
    public const string Gone = "gone";
}

// ---------- Sharing ----------
public sealed record ChangeRoleRequest(string Role);
public sealed record CreateInvitationRequest(string Role, string? RecipientEmail);
public sealed record InvitationCreatedDto(string Token, string Key, DateTimeOffset ExpiresAt);
public sealed record InvitationRefRequest(string? Token, string? Key);
public sealed record InvitationInfoDto(string Key, string Kind, string TargetId, string TargetName, string InvitedByName, string Role, DateTimeOffset ExpiresAt, string Status, bool IntendedForYou);
public sealed record ActiveInvitationDto(string Key, string Role, string? RecipientEmail, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt);
public sealed record AcceptedDto(string Kind, string TargetId);

// ---------- Households ----------
public sealed record CreateHouseholdRequest(string Name);
public sealed record RenameHouseholdRequest(string Name);
public sealed record HouseholdMemberDto(string UserId, string DisplayName, string Role, DateTimeOffset JoinedAt);
public sealed record HouseholdDto(string Id, string Name, string Role, List<HouseholdMemberDto> Members);

// ---------- Preferences & push ----------
public sealed record CategoryDto(string Id, string Name, string Icon, string Colour, int Order, bool IsCustom);
public sealed record NotificationSettingsDto(bool Enabled, bool ItemsAdded, bool ListChanged, bool TripCompleted, bool Invitations, bool Household, List<string> MutedLists);
public sealed record PreferencesDto(string? PreferredLanguage, List<CategoryDto>? Categories, NotificationSettingsDto Notifications);
public sealed record PreferencesPatchDto(string? PreferredLanguage, List<CategoryDto>? Categories, NotificationSettingsDto? Notifications);
public sealed record PushSubscribeRequest(string DeviceId, string Endpoint, string P256dh, string Auth, string? Platform);
public sealed record PublicConfigDto(string VapidPublicKey, string RegistrationMode, int ActiveListPollSeconds, int DashboardPollSeconds);

// ---------- History ----------
public sealed record ProductHistoryDto(string Key, string Name, string CategoryId, long LastQuantityMilli, string LastUnit, int PurchaseCount, DateTimeOffset LastPurchasedAt, long? LastPriceMinor, string? Currency);
public sealed record TripItemDto(string Name, long QuantityMilli, string Unit, long? PriceMinor);
public sealed record TripDto(string Id, string ListId, string ListName, DateTimeOffset CompletedAt, string? CompletedBy, string? CompletedByName, int ItemCount, long? TotalMinor, string Currency, List<TripItemDto> Items);
public sealed record PageDto<T>(List<T> Items, string? Continuation);

// ---------- Admin ----------
public sealed record AdminUserDto(string UserId, string DisplayName, string Email, string Role, string Status, DateTimeOffset RegistrationDate, DateTimeOffset? LastLoginDate);
public sealed record AdminUserPatch(string? Status, string? Role);
public sealed record AllowlistEntryDto(string Id, string Email, DateTimeOffset AddedAt, string AddedBy, bool Enabled);
public sealed record AddAllowlistRequest(string Email);
public sealed record AdminConfigDto(string RegistrationMode, Dictionary<string, int> Limits);
public sealed record AdminConfigPatch(string? RegistrationMode, Dictionary<string, int>? Limits);
public sealed record AdminStatsDto(int RegisteredUsers, int ActiveUsers, int PendingUsers, int DisabledUsers, int AllowlistEntries);
