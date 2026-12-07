using Microsoft.Extensions.Options;
using ShoppingList.Api.Infrastructure;
using ShoppingList.Api.Storage;

namespace ShoppingList.Api.Auth;

public sealed record RefreshResult(string UserId, string SessionId, string? NewRefreshToken);

/// <summary>
/// Rotating refresh tokens ("{userId}.{sessionId}.{secret}"), stored only as hashes. Each refresh issues a
/// new secret; presenting the previous secret within a short grace window (parallel tabs) is tolerated,
/// later reuse is treated as theft and revokes the session.
/// </summary>
public sealed class SessionService(ISessionRepository sessions, IOptions<AuthOptions> options, TimeProvider clock)
{
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(60);

    public async Task<string> CreateAsync(string userId, string? device, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        // Opportunistic cleanup of this user's expired sessions (bounded partition, no scans).
        foreach (var old in await sessions.ListAsync(userId, ct))
            if (old.ExpiresAt < now) await sessions.DeleteAsync(userId, old.RowKey, ct);

        var sessionId = Guid.NewGuid().ToString("N");
        var secret = Hashing.RandomToken();
        await sessions.AddAsync(new SessionEntity
        {
            PartitionKey = userId, RowKey = sessionId, SecretHash = Hashing.Sha256Hex(secret), CreatedAt = now, RotatedAt = now,
            LastUsedAt = now, ExpiresAt = now.AddDays(options.Value.SessionDays), Device = device is null ? null : TextNormalizer.Clean(device, 120),
        }, ct);
        return $"{userId}.{sessionId}.{secret}";
    }

    public static (string UserId, string SessionId, string Secret)? Parse(string? token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 300) return null;
        var parts = token.Split('.');
        if (parts.Length != 3 || !Keys.IsValidId(parts[0]) || !Keys.IsValidId(parts[1]) || parts[2].Length < 20) return null;
        return (parts[0], parts[1], parts[2]);
    }

    public async Task<RefreshResult?> RefreshAsync(string? refreshToken, CancellationToken ct)
    {
        var parsed = Parse(refreshToken);
        if (parsed is null) return null;
        var (userId, sessionId, secret) = parsed.Value;
        var session = await sessions.GetAsync(userId, sessionId, ct);
        var now = clock.GetUtcNow();
        if (session is null || session.ExpiresAt < now) return null;
        var hash = Hashing.Sha256Hex(secret);

        if (Hashing.FixedTimeEquals(hash, session.SecretHash))
        {
            var newSecret = Hashing.RandomToken();
            session.PreviousSecretHash = session.SecretHash;
            session.SecretHash = Hashing.Sha256Hex(newSecret);
            session.RotatedAt = now;
            session.LastUsedAt = now;
            try
            {
                await sessions.UpdateAsync(session, ct);
            }
            catch (ConcurrencyException)
            {
                // Another tab rotated at the same moment: accept without rotating; its cookie wins.
                return new RefreshResult(userId, sessionId, null);
            }
            return new RefreshResult(userId, sessionId, $"{userId}.{sessionId}.{newSecret}");
        }

        if (session.PreviousSecretHash is not null && Hashing.FixedTimeEquals(hash, session.PreviousSecretHash))
        {
            if (now - session.RotatedAt <= Grace) return new RefreshResult(userId, sessionId, null);
            await sessions.DeleteAsync(userId, sessionId, ct); // reuse of an old token: revoke
        }
        return null;
    }

    public async Task RevokeAsync(string? refreshToken, CancellationToken ct)
    {
        var parsed = Parse(refreshToken);
        if (parsed is null) return;
        var session = await sessions.GetAsync(parsed.Value.UserId, parsed.Value.SessionId, ct);
        if (session is not null && Hashing.FixedTimeEquals(Hashing.Sha256Hex(parsed.Value.Secret), session.SecretHash))
            await sessions.DeleteAsync(parsed.Value.UserId, parsed.Value.SessionId, ct);
    }

    public Task RevokeAllAsync(string userId, CancellationToken ct) => sessions.DeleteAllAsync(userId, ct);
}
