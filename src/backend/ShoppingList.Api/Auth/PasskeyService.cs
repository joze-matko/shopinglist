using System.Buffers.Text;
using System.Text;
using System.Text.Json;
using Fido2NetLib;
using Fido2NetLib.Objects;
using Microsoft.Extensions.Logging;
using ShoppingList.Api.Application;
using ShoppingList.Api.Contracts;
using ShoppingList.Api.Infrastructure;
using ShoppingList.Api.Storage;

namespace ShoppingList.Api.Auth;

/// <summary>
/// Passkey (WebAuthn) sign-in. Free and self-contained: no third-party identity provider.
/// <list type="bullet">
/// <item>Sign-in uses discoverable credentials: the browser returns the user handle (our user id), so the
/// credential is a point read in the user's partition.</item>
/// <item>New accounts are created only through a one-time setup link an administrator issues for an
/// allowlisted email; signed-in users (e.g. Google accounts) can add passkeys in Settings.</item>
/// <item>The relying party is the page's origin, which must be an allowed CORS origin. Each challenge is
/// bound to that origin, single use and valid for five minutes.</item>
/// </list>
/// </summary>
public sealed class PasskeyService(
    IPasskeyRepository passkeys,
    IUserRepository users,
    IConfigurationRepository configRepo,
    AuthService auth,
    TimeProvider clock,
    ILogger<PasskeyService> logger)
{
    public const int MaxPasskeysPerUser = 10;
    public static readonly TimeSpan SetupLinkLifetime = TimeSpan.FromDays(7);
    private static readonly TimeSpan ChallengeLifetime = TimeSpan.FromMinutes(5);
    private const string RpName = "Shopping List";

    // ---------------------------------------------------------------- sign-in

    public Task<PasskeyOptionsDto> BeginSignInAsync(string origin, CancellationToken ct)
    {
        var options = Fido(origin).GetAssertionOptions(new GetAssertionOptionsParams
        {
            AllowedCredentials = [], // discoverable: the authenticator offers this site's passkeys
            UserVerification = UserVerificationRequirement.Required,
        });
        return StoreAsync(new WebAuthnChallengeEntity { Purpose = "signin", Origin = origin, OptionsJson = options.ToJson() }, ct);
    }

    public async Task<UserEntity> CompleteSignInAsync(string origin, string? challengeId, JsonElement credential, CancellationToken ct)
    {
        var challenge = await TakeAsync(challengeId, "signin", origin, ct);
        var raw = Parse<AuthenticatorAssertionRawResponse>(credential);
        var userHandle = raw.Response?.UserHandle;
        var userId = userHandle is { Length: > 0 and <= 64 } ? Encoding.UTF8.GetString(userHandle) : null;
        if (!Keys.IsValidId(userId) || raw.RawId is not { Length: > 0 and <= 1023 }) throw Invalid();
        var credentialHash = CredentialHash(raw.RawId);
        var passkey = await passkeys.GetAsync(userId!, credentialHash, ct) ?? throw Invalid();

        VerifyAssertionResult result;
        try
        {
            result = await Fido(origin).MakeAssertionAsync(new MakeAssertionParams
            {
                AssertionResponse = raw,
                OriginalOptions = AssertionOptions.FromJson(challenge.OptionsJson),
                StoredPublicKey = Base64Url.DecodeFromChars(passkey.PublicKey),
                StoredSignatureCounter = (uint)passkey.SignCount,
                IsUserHandleOwnerOfCredentialIdCallback = (p, _) =>
                    Task.FromResult(p.UserHandle.AsSpan().SequenceEqual(userHandle) && CredentialHash(p.CredentialId) == credentialHash),
            }, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogInformation("Passkey assertion rejected: {Reason}", ex.GetType().Name);
            throw Invalid();
        }

        passkey.SignCount = result.SignCount;
        passkey.LastUsedAt = clock.GetUtcNow();
        try
        {
            await passkeys.UpdateAsync(passkey, ct);
        }
        catch (ConcurrencyException)
        {
            // A parallel sign-in updated it; the counter only matters for clone detection.
        }
        var user = await users.GetAsync(userId!, ct) ?? throw Invalid();
        return await auth.SignInUserAsync(user, ct);
    }

    // ---------------------------------------------------------------- setup links (new accounts)

    /// <summary>Issues (or replaces) the one-time setup link of an allowlist entry. Admin-only; checked by the caller.</summary>
    public async Task<PasskeySetupLinkDto> CreateSetupLinkAsync(string allowlistId, CancellationToken ct)
    {
        if (!IsAllowlistId(allowlistId)) throw ApiException.NotFound();
        var entry = await configRepo.GetAllowedAsync(allowlistId, ct) ?? throw ApiException.NotFound();
        if (!entry.Enabled) throw ApiException.BadRequest("allowlist_disabled");
        if (await auth.FindByEmailAsync(entry.Email, ct) is not null) throw ApiException.Conflict("account_exists");
        var secret = Hashing.RandomToken();
        entry.PasskeySetupHash = Hashing.Sha256Hex(secret);
        entry.PasskeySetupExpiresAt = clock.GetUtcNow().Add(SetupLinkLifetime);
        if (!await configRepo.TryUpdateAllowedAsync(entry, ct)) throw new ConcurrencyException("Allowlist entry changed.");
        return new PasskeySetupLinkDto($"{allowlistId}.{secret}", entry.Email, entry.PasskeySetupExpiresAt.Value);
    }

    /// <summary>Tells the setup page which account the link is for (the link itself is the secret).</summary>
    public async Task<PasskeySetupInfoDto> CheckSetupAsync(string? token, CancellationToken ct)
    {
        var (entry, _) = await ValidateSetupAsync(token, ct);
        return new PasskeySetupInfoDto(entry.Email);
    }

    public async Task<PasskeyOptionsDto> BeginRegistrationAsync(string origin, string? token, string? displayName, CancellationToken ct)
    {
        var (entry, hash) = await ValidateSetupAsync(token, ct);
        var userId = Guid.NewGuid().ToString("N");
        var name = TextNormalizer.Clean(displayName, 60) is { Length: > 0 } n ? n : entry.Email.Split('@')[0];
        var options = Fido(origin).RequestNewCredential(NewCredentialParams(userId, entry.Email, name, []));
        return await StoreAsync(new WebAuthnChallengeEntity
        {
            Purpose = "register", Origin = origin, OptionsJson = options.ToJson(), UserId = userId, SetupId = entry.RowKey, SetupHash = hash, DisplayName = name,
        }, ct);
    }

    public async Task<UserEntity> CompleteRegistrationAsync(string origin, string? challengeId, JsonElement credential, string? deviceName, CancellationToken ct)
    {
        var challenge = await TakeAsync(challengeId, "register", origin, ct);
        var registered = await VerifyRegistrationAsync(origin, challenge, credential, ct);

        // Redeem the setup link: it must still be the one this ceremony started with (single use).
        var entry = await configRepo.GetAllowedAsync(challenge.SetupId!, ct);
        if (entry is null || !entry.Enabled || entry.PasskeySetupHash is null || entry.PasskeySetupExpiresAt < clock.GetUtcNow()
            || !Hashing.FixedTimeEquals(entry.PasskeySetupHash, challenge.SetupHash ?? ""))
            throw ApiException.NotFound("setup_link_invalid");
        if (await auth.FindByEmailAsync(entry.Email, ct) is not null) throw ApiException.Conflict("account_exists");
        entry.PasskeySetupHash = null;
        entry.PasskeySetupExpiresAt = null;
        if (!await configRepo.TryUpdateAllowedAsync(entry, ct)) throw ApiException.NotFound("setup_link_invalid");

        return await auth.RegisterWithPasskeyAsync(challenge.UserId!, entry.Email, challenge.DisplayName ?? "", ToEntity(registered, deviceName), ct);
    }

    // ---------------------------------------------------------------- signed-in users

    public async Task<List<PasskeyDto>> ListAsync(CurrentUser user, CancellationToken ct) =>
        [.. (await passkeys.ListAsync(user.UserId, ct)).OrderBy(p => p.CreatedAt).Select(ToDto)];

    public async Task<PasskeyOptionsDto> BeginAddAsync(CurrentUser user, string origin, CancellationToken ct)
    {
        var existing = await passkeys.ListAsync(user.UserId, ct);
        if (existing.Count >= MaxPasskeysPerUser) throw ApiException.Limit("passkey_limit");
        var exclude = existing.Select(p => new PublicKeyCredentialDescriptor(Base64Url.DecodeFromChars(p.CredentialId))).ToList();
        var options = Fido(origin).RequestNewCredential(NewCredentialParams(user.UserId, user.Email, user.DisplayName, exclude));
        return await StoreAsync(new WebAuthnChallengeEntity { Purpose = "add", Origin = origin, OptionsJson = options.ToJson(), UserId = user.UserId }, ct);
    }

    public async Task<PasskeyDto> CompleteAddAsync(CurrentUser user, string origin, string? challengeId, JsonElement credential, string? deviceName, CancellationToken ct)
    {
        var challenge = await TakeAsync(challengeId, "add", origin, ct);
        if (challenge.UserId != user.UserId) throw ApiException.BadRequest("passkey_expired");
        var registered = await VerifyRegistrationAsync(origin, challenge, credential, ct);
        if ((await passkeys.ListAsync(user.UserId, ct)).Count >= MaxPasskeysPerUser) throw ApiException.Limit("passkey_limit");
        var entity = ToEntity(registered, deviceName);
        if (!await passkeys.TryAddAsync(user.UserId, entity, ct)) throw ApiException.Conflict("passkey_exists");
        return ToDto(entity);
    }

    /// <summary>Removes a passkey. The last passkey of an account that has no other sign-in method is kept.</summary>
    public async Task DeleteAsync(CurrentUser user, string id, CancellationToken ct)
    {
        if (!IsAllowlistId(id)) throw ApiException.NotFound(); // same shape: 64 lower-case hex
        var all = await passkeys.ListAsync(user.UserId, ct);
        if (!all.Any(p => p.RowKey == Keys.Passkey(id))) throw ApiException.NotFound();
        var profile = await users.GetAsync(user.UserId, ct) ?? throw ApiException.NotFound();
        var passkeyOnly = profile.IdentityKey.StartsWith("passkey:", StringComparison.Ordinal);
        if (passkeyOnly && all.Count == 1) throw ApiException.Conflict("last_passkey");
        await passkeys.DeleteAsync(user.UserId, id, ct);
        logger.LogInformation("User {UserId} removed a passkey", user.UserId);
    }

    // ---------------------------------------------------------------- helpers

    private static Fido2 Fido(string origin) => new(new Fido2Configuration
    {
        RPID = new Uri(origin).Host,
        RPName = RpName,
        Origins = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { origin },
        Timeout = (uint)ChallengeLifetime.TotalMilliseconds,
    }, null);

    private static RequestNewCredentialParams NewCredentialParams(string userId, string email, string displayName, IReadOnlyList<PublicKeyCredentialDescriptor> exclude) => new()
    {
        User = new Fido2User { Id = Encoding.UTF8.GetBytes(userId), Name = email, DisplayName = displayName },
        ExcludeCredentials = exclude,
        AuthenticatorSelection = new AuthenticatorSelection
        {
            ResidentKey = ResidentKeyRequirement.Required, // discoverable, so sign-in needs no username
            UserVerification = UserVerificationRequirement.Required, // Face ID / fingerprint / device PIN
        },
        AttestationPreference = AttestationConveyancePreference.None,
    };

    private async Task<RegisteredPublicKeyCredential> VerifyRegistrationAsync(string origin, WebAuthnChallengeEntity challenge, JsonElement credential, CancellationToken ct)
    {
        var raw = Parse<AuthenticatorAttestationRawResponse>(credential);
        try
        {
            return await Fido(origin).MakeNewCredentialAsync(new MakeNewCredentialParams
            {
                AttestationResponse = raw,
                OriginalOptions = CredentialCreateOptions.FromJson(challenge.OptionsJson),
                // Uniqueness is enforced by the conditional insert of the credential row.
                IsCredentialIdUniqueToUserCallback = (_, _) => Task.FromResult(true),
            }, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogInformation("Passkey registration rejected: {Reason}", ex.GetType().Name);
            throw ApiException.BadRequest("invalid_passkey");
        }
    }

    private async Task<(AllowedUserEntity Entry, string Hash)> ValidateSetupAsync(string? token, CancellationToken ct)
    {
        var invalid = ApiException.NotFound("setup_link_invalid");
        if (string.IsNullOrEmpty(token) || token.Length > 200) throw invalid;
        var parts = token.Split('.');
        if (parts.Length != 2 || !IsAllowlistId(parts[0]) || parts[1].Length < 20) throw invalid;
        var entry = await configRepo.GetAllowedAsync(parts[0], ct);
        var hash = Hashing.Sha256Hex(parts[1]);
        if (entry is null || !entry.Enabled || entry.PasskeySetupHash is null || entry.PasskeySetupExpiresAt < clock.GetUtcNow()
            || !Hashing.FixedTimeEquals(hash, entry.PasskeySetupHash))
            throw invalid;
        if (await auth.FindByEmailAsync(entry.Email, ct) is not null) throw ApiException.Conflict("account_exists");
        return (entry, hash);
    }

    private async Task<PasskeyOptionsDto> StoreAsync(WebAuthnChallengeEntity challenge, CancellationToken ct)
    {
        challenge.RowKey = Guid.NewGuid().ToString("N");
        challenge.ExpiresAt = clock.GetUtcNow().Add(ChallengeLifetime);
        await passkeys.AddChallengeAsync(challenge, ct);
        using var doc = JsonDocument.Parse(challenge.OptionsJson);
        return new PasskeyOptionsDto(challenge.RowKey, doc.RootElement.Clone());
    }

    private async Task<WebAuthnChallengeEntity> TakeAsync(string? challengeId, string purpose, string origin, CancellationToken ct)
    {
        var expired = ApiException.BadRequest("passkey_expired");
        if (!Keys.IsValidId(challengeId)) throw expired;
        var challenge = await passkeys.TakeChallengeAsync(challengeId!, ct);
        if (challenge is null || challenge.Purpose != purpose || challenge.ExpiresAt < clock.GetUtcNow()
            || !string.Equals(challenge.Origin, origin, StringComparison.OrdinalIgnoreCase))
            throw expired;
        return challenge;
    }

    private static T Parse<T>(JsonElement credential) where T : class
    {
        try
        {
            return credential.ValueKind == JsonValueKind.Object ? credential.Deserialize<T>() ?? throw Invalid() : throw Invalid();
        }
        catch (JsonException)
        {
            throw ApiException.BadRequest("invalid_passkey");
        }
    }

    private PasskeyEntity ToEntity(RegisteredPublicKeyCredential c, string? deviceName) => new()
    {
        RowKey = Keys.Passkey(CredentialHash(c.Id)),
        CredentialId = Hashing.Base64Url(c.Id),
        PublicKey = Hashing.Base64Url(c.PublicKey),
        SignCount = c.SignCount,
        Name = TextNormalizer.Clean(deviceName, 60) is { Length: > 0 } n ? n : null,
        AaGuid = c.AaGuid == Guid.Empty ? null : c.AaGuid.ToString(),
        Transports = c.Transports is { Length: > 0 } t ? string.Join(",", t) : null,
        BackupEligible = c.IsBackupEligible,
        CreatedAt = clock.GetUtcNow(),
    };

    private static PasskeyDto ToDto(PasskeyEntity p) => new(p.RowKey[Keys.PasskeyPrefix.Length..], p.Name, p.CreatedAt, p.LastUsedAt, p.BackupEligible);

    private static string CredentialHash(byte[] credentialId) => Hashing.Sha256Hex(Hashing.Base64Url(credentialId));

    private static bool IsAllowlistId(string? id) => id is { Length: 64 } && id.All(char.IsAsciiHexDigitLower);

    private static ApiException Invalid() => ApiException.Unauthorized("invalid_passkey");
}
