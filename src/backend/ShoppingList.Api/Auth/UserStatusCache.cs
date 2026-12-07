using Microsoft.Extensions.Caching.Memory;
using ShoppingList.Api.Storage;

namespace ShoppingList.Api.Auth;

/// <summary>
/// Caches user profiles for 60 s per instance so authentication does not read storage on every request.
/// Consequence (documented): disabling a user takes effect within ≤ 60 s on other instances, immediately
/// on the instance that processed the change.
/// </summary>
public sealed class UserStatusCache(IUserRepository users, IMemoryCache cache)
{
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(60);

    public async Task<UserEntity?> GetAsync(string userId, CancellationToken ct)
    {
        if (cache.TryGetValue<UserEntity?>(Key(userId), out var cached)) return cached;
        var user = await users.GetAsync(userId, ct);
        cache.Set(Key(userId), user, Ttl);
        return user;
    }

    public void Invalidate(string userId) => cache.Remove(Key(userId));

    private static string Key(string userId) => "user:" + userId;
}
