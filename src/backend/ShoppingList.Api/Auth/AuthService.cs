using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ShoppingList.Api.Application;
using ShoppingList.Api.Infrastructure;
using ShoppingList.Api.Storage;

namespace ShoppingList.Api.Auth;

/// <summary>
/// Sign-in and registration. The identity key is (provider, stable subject) — never the email — so an
/// email change at the provider or a second provider cannot take over an account. Automatic account
/// linking by email is intentionally not supported.
/// </summary>
public sealed class AuthService(
    IUserRepository users,
    IUserIdentityRepository identities,
    IConfigurationRepository configRepo,
    IInvitationRepository invitations,
    AppConfigService config,
    IOptions<AdminOptions> adminOptions,
    UserStatusCache statusCache,
    TimeProvider clock,
    ILogger<AuthService> logger)
{
    public async Task<UserEntity> SignInAsync(ExternalIdentity identity, string? invitationToken, CancellationToken ct)
    {
        if (!identity.EmailVerified) throw ApiException.Forbidden("email_not_verified");
        var key = Keys.Identity(identity.Provider, identity.Subject);
        var existing = await identities.FindAsync(key, ct);
        if (existing is not null)
        {
            var user = await users.GetAsync(existing.UserId, ct) ?? throw ApiException.Forbidden("account_disabled");
            return await CompleteSignInAsync(user, identity, ct);
        }
        var created = await RegisterAsync(identity, key, invitationToken, ct);
        return await CompleteSignInAsync(created, identity, ct);
    }

    /// <summary>Signs in an existing account whose credential was verified by the caller (passkeys).</summary>
    public Task<UserEntity> SignInUserAsync(UserEntity user, CancellationToken ct) =>
        CompleteSignInAsync(user, new ExternalIdentity("passkey", "", user.Email, true, user.DisplayName), ct);

    /// <summary>The account registered with this email, if any (email index verified against the profile).</summary>
    public async Task<UserEntity?> FindByEmailAsync(string email, CancellationToken ct)
    {
        var index = await identities.FindAsync(Keys.EmailIndex(email), ct);
        if (index is null) return null;
        var user = await users.GetAsync(index.UserId, ct);
        return user is not null && string.Equals(user.EmailHash, Hashing.EmailHash(email), StringComparison.Ordinal) ? user : null;
    }

    /// <summary>
    /// Creates an account from an administrator-issued passkey setup link. The administrator's allowlist entry
    /// is the admission (registration mode is not consulted); the user limit still applies. Profile and first
    /// passkey are written atomically in the user's partition, then the identity mapping and email index.
    /// </summary>
    public async Task<UserEntity> RegisterWithPasskeyAsync(string userId, string email, string displayName, PasskeyEntity passkey, CancellationToken ct)
    {
        var (_, limits) = await config.GetAsync(ct);
        var bootstrap = IsBootstrapAdmin(email);
        if (!await config.TryReserveUserSlotAsync(bootstrap ? int.MaxValue : limits.MaxUsers, ct)) throw ApiException.Forbidden("user_limit_reached");
        var now = clock.GetUtcNow();
        var identityKey = Keys.Identity("passkey", passkey.CredentialId);
        var user = new UserEntity
        {
            UserId = userId,
            DisplayName = TextNormalizer.Clean(displayName, 60) is { Length: > 0 } n ? n : email.Split('@')[0],
            Email = email,
            EmailHash = Hashing.EmailHash(email),
            EmailVerified = true, // vouched for by the administrator who issued the setup link
            Role = bootstrap ? "SystemAdmin" : "User",
            Status = "Active",
            RegistrationDate = now,
            LastLoginDate = now,
            IdentityKey = identityKey,
        };
        try
        {
            await users.AddWithPasskeyAsync(user, passkey, ct);
        }
        catch (ConcurrencyException)
        {
            await config.ReleaseUserSlotAsync(ct);
            throw ApiException.Conflict();
        }
        await identities.TryAddAsync(identityKey, new IdentityEntity { UserId = userId, Provider = "passkey", ProviderSubjectHash = identityKey, CreatedAt = now }, ct);
        await identities.UpsertEmailIndexAsync(email, userId, ct);
        logger.LogInformation("Registered user {UserId} with a passkey setup link", userId);
        return await CompleteSignInAsync(user, new ExternalIdentity("passkey", "", email, true, user.DisplayName), ct);
    }

    private async Task<UserEntity> CompleteSignInAsync(UserEntity user, ExternalIdentity identity, CancellationToken ct)
    {
        if (user.Status == "Disabled" || user.Status == "Deleting") throw ApiException.Forbidden("account_disabled");
        if (user.Status == "PendingApproval") throw ApiException.Forbidden("pending_approval");
        var now = clock.GetUtcNow();
        var changed = false;
        if (user.LastLoginDate is null || now - user.LastLoginDate > TimeSpan.FromHours(1)) { user.LastLoginDate = now; changed = true; }
        if (!string.Equals(user.Email, identity.Email, StringComparison.OrdinalIgnoreCase))
        {
            // Verified email changed at the provider: keep profile and email index current.
            user.Email = identity.Email;
            user.EmailHash = Hashing.EmailHash(identity.Email);
            await identities.UpsertEmailIndexAsync(identity.Email, user.UserId, ct);
            changed = true;
        }
        if (IsBootstrapAdmin(identity.Email) && user.Role != "SystemAdmin") { user.Role = "SystemAdmin"; changed = true; }
        if (changed)
        {
            try
            {
                await users.UpdateAsync(user, ct);
            }
            catch (ConcurrencyException)
            {
                user = await users.GetAsync(user.UserId, ct) ?? user;
            }
        }
        statusCache.Invalidate(user.UserId);
        return user;
    }

    private bool IsBootstrapAdmin(string email) =>
        adminOptions.Value.BootstrapEmails.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(e => string.Equals(Hashing.NormalizeEmail(e), Hashing.NormalizeEmail(email), StringComparison.Ordinal));

    private async Task<UserEntity> RegisterAsync(ExternalIdentity identity, string identityKey, string? invitationToken, CancellationToken ct)
    {
        var (mode, limits) = await config.GetAsync(ct);
        var emailHash = Hashing.EmailHash(identity.Email);
        var bootstrap = IsBootstrapAdmin(identity.Email);
        if (!bootstrap)
        {
            switch (mode)
            {
                case RegistrationMode.Disabled:
                    throw ApiException.Forbidden("registration_closed");
                case RegistrationMode.Allowlist:
                    var allowed = await configRepo.GetAllowedAsync(emailHash, ct);
                    if (allowed is null || !allowed.Enabled) throw ApiException.Forbidden("not_allowlisted");
                    break;
                case RegistrationMode.InvitationOnly:
                    if (!await HasValidInvitationAsync(invitationToken, emailHash, ct)) throw ApiException.Forbidden("invitation_required");
                    break;
                case RegistrationMode.Public:
                    break;
            }
        }
        if (!await config.TryReserveUserSlotAsync(bootstrap ? int.MaxValue : limits.MaxUsers, ct)) throw ApiException.Forbidden("user_limit_reached");

        var now = clock.GetUtcNow();
        var user = new UserEntity
        {
            UserId = Guid.NewGuid().ToString("N"),
            DisplayName = TextNormalizer.Clean(identity.Name, 60),
            Email = identity.Email,
            EmailHash = emailHash,
            EmailVerified = true,
            Role = bootstrap ? "SystemAdmin" : "User",
            Status = "Active",
            RegistrationDate = now,
            LastLoginDate = now,
            IdentityKey = identityKey,
        };
        // Recoverable write order: profile first, then the identity mapping (insert-only). If two first
        // sign-ins race, only one mapping insert wins; the loser removes its orphan profile and uses the winner.
        await users.AddAsync(user, ct);
        var inserted = await identities.TryAddAsync(identityKey, new IdentityEntity
        {
            UserId = user.UserId, Provider = identity.Provider, ProviderSubjectHash = identityKey, CreatedAt = now,
        }, ct);
        if (!inserted)
        {
            await users.DeleteAsync(user.UserId, ct);
            await config.ReleaseUserSlotAsync(ct);
            var winner = await identities.FindAsync(identityKey, ct) ?? throw ApiException.Conflict();
            return await users.GetAsync(winner.UserId, ct) ?? throw ApiException.Conflict();
        }
        await identities.UpsertEmailIndexAsync(identity.Email, user.UserId, ct);
        logger.LogInformation("Registered user {UserId} (mode {Mode})", user.UserId, mode);
        return user;
    }

    private async Task<bool> HasValidInvitationAsync(string? token, string emailHash, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 200) return false;
        var inv = await invitations.GetAsync(Hashing.Sha256Hex(token), ct);
        return inv is not null && inv.Status == "Pending" && inv.ExpiresAt > clock.GetUtcNow()
            && (inv.RecipientEmailHash is null || inv.RecipientEmailHash == emailHash);
    }
}
