using ShoppingList.Api.Contracts;
using ShoppingList.Api.Infrastructure;
using ShoppingList.Api.Storage;

namespace ShoppingList.Api.Application;

/// <summary>System administration. Every method requires <see cref="CurrentUser.IsAdmin"/> (checked by the caller and here).</summary>
public sealed class AdminService(
    IUserRepository users,
    IConfigurationRepository configRepo,
    ISessionRepository sessions,
    AppConfigService config,
    Auth.UserStatusCache userCache,
    Auth.PasskeyService passkeys,
    TimeProvider clock)
{
    private static void RequireAdmin(CurrentUser user)
    {
        if (!user.IsAdmin) throw ApiException.Forbidden();
    }

    public async Task<PageDto<AdminUserDto>> ListUsersAsync(CurrentUser admin, string? continuation, CancellationToken ct)
    {
        RequireAdmin(admin);
        var (items, next) = await users.ListAsync(continuation, 50, ct);
        return new PageDto<AdminUserDto>([.. items.Select(ToDto)], next);
    }

    private static AdminUserDto ToDto(UserEntity u) => new(u.UserId, u.DisplayName, u.Email, u.Role, u.Status, u.RegistrationDate, u.LastLoginDate);

    public async Task UpdateUserAsync(CurrentUser admin, string userId, AdminUserPatch patch, CancellationToken ct)
    {
        RequireAdmin(admin);
        Keys.RequireId(userId, "userId");
        if (userId == admin.UserId) throw ApiException.Conflict("cannot_modify_self");
        if (patch.Status is not (null or "Active" or "Disabled" or "PendingApproval")) throw ApiException.BadRequest();
        if (patch.Role is not (null or "User" or "SystemAdmin")) throw ApiException.BadRequest();
        var u = await users.GetAsync(userId, ct) ?? throw ApiException.NotFound();
        if (u.Status == "Deleting") throw ApiException.Conflict();
        if (patch.Status is not null) u.Status = patch.Status;
        if (patch.Role is not null) u.Role = patch.Role;
        try
        {
            await users.UpdateAsync(u, ct);
        }
        catch (ConcurrencyException)
        {
            throw ApiException.Conflict();
        }
        userCache.Invalidate(userId);
        if (u.Status == "Disabled") await sessions.DeleteAllAsync(userId, ct); // sign out everywhere
    }

    public async Task<List<AllowlistEntryDto>> GetAllowlistAsync(CurrentUser admin, CancellationToken ct)
    {
        RequireAdmin(admin);
        return [.. (await configRepo.GetAllowlistAsync(ct)).OrderBy(a => a.Email).Select(a => new AllowlistEntryDto(a.RowKey, a.Email, a.AddedAt, a.AddedBy, a.Enabled))];
    }

    public async Task<AllowlistEntryDto> AddAllowlistAsync(CurrentUser admin, string email, CancellationToken ct)
    {
        RequireAdmin(admin);
        var normalized = Hashing.NormalizeEmail(email ?? "");
        if (normalized.Length is 0 or > 254 || !System.Net.Mail.MailAddress.TryCreate(normalized, out _)) throw ApiException.BadRequest("invalid_email");
        var entity = new AllowedUserEntity
        {
            PartitionKey = Keys.AllowlistPartition, RowKey = Hashing.EmailHash(normalized), Email = normalized, AddedAt = clock.GetUtcNow(), AddedBy = admin.Email, Enabled = true,
        };
        await configRepo.UpsertAllowedAsync(entity, ct);
        return new AllowlistEntryDto(entity.RowKey, entity.Email, entity.AddedAt, entity.AddedBy, true);
    }

    public async Task RemoveAllowlistAsync(CurrentUser admin, string id, CancellationToken ct)
    {
        RequireAdmin(admin);
        if (id.Length != 64 || !id.All(char.IsAsciiHexDigitLower)) throw ApiException.NotFound();
        await configRepo.DeleteAllowedAsync(id, ct);
    }

    /// <summary>One-time link with which the allowlisted person creates their account with a passkey (no Google needed).</summary>
    public Task<PasskeySetupLinkDto> CreatePasskeySetupLinkAsync(CurrentUser admin, string allowlistId, CancellationToken ct)
    {
        RequireAdmin(admin);
        return passkeys.CreateSetupLinkAsync(allowlistId, ct);
    }

    public async Task<AdminConfigDto> GetConfigAsync(CurrentUser admin, CancellationToken ct)
    {
        RequireAdmin(admin);
        var (mode, limits) = await config.GetAsync(ct);
        return new AdminConfigDto(mode.ToString(), limits.ToDictionary());
    }

    public async Task<AdminConfigDto> UpdateConfigAsync(CurrentUser admin, AdminConfigPatch patch, CancellationToken ct)
    {
        RequireAdmin(admin);
        RegistrationMode? mode = null;
        if (patch.RegistrationMode is not null)
        {
            if (!Enum.TryParse<RegistrationMode>(patch.RegistrationMode, out var m) || !Enum.IsDefined(m)) throw ApiException.BadRequest();
            mode = m;
        }
        if (patch.Limits is not null)
        {
            var known = new Limits().ToDictionary().Keys.ToHashSet();
            if (patch.Limits.Keys.Any(k => !known.Contains(k)) || patch.Limits.Values.Any(v => v < 0)) throw ApiException.BadRequest();
        }
        await config.UpdateAsync(mode, patch.Limits, admin.Email, ct);
        return await GetConfigAsync(admin, ct);
    }

    /// <summary>Scans the Users table (bounded by MaxUsers; admin-only and rare).</summary>
    public async Task<AdminStatsDto> GetStatsAsync(CurrentUser admin, CancellationToken ct)
    {
        RequireAdmin(admin);
        var all = new List<UserEntity>();
        string? cont = null;
        do
        {
            var (items, next) = await users.ListAsync(cont, 1000, ct);
            all.AddRange(items);
            cont = next;
        } while (cont is not null && all.Count < 100_000);
        var allow = await configRepo.GetAllowlistAsync(ct);
        return new AdminStatsDto(all.Count, all.Count(u => u.Status == "Active"), all.Count(u => u.Status == "PendingApproval"), all.Count(u => u.Status == "Disabled"), allow.Count);
    }
}
