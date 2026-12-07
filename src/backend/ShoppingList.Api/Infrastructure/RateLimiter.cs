using System.Collections.Concurrent;

namespace ShoppingList.Api.Infrastructure;

/// <summary>
/// Per-instance fixed-window rate limiter (first line of abuse protection). It is NOT a global limit:
/// each scaled-out instance counts separately. The effective global ceiling is bounded by the Function
/// App's maximum instance count; durable per-user quotas (lists, items, invitations, notifications)
/// are enforced in Table Storage. See docs/security.md.
/// </summary>
public sealed class RateLimiter(TimeProvider clock)
{
    private readonly ConcurrentDictionary<string, Window> _windows = new();

    private sealed class Window
    {
        public long Start;
        public int Count;
    }

    public bool TryAcquire(string key, int limit, TimeSpan period)
    {
        var now = clock.GetUtcNow().ToUnixTimeMilliseconds();
        var w = _windows.GetOrAdd(key, _ => new Window { Start = now });
        lock (w)
        {
            if (now - w.Start >= period.TotalMilliseconds)
            {
                w.Start = now;
                w.Count = 0;
            }
            w.Count++;
            if (_windows.Count > 50_000) Trim(now);
            return w.Count <= limit;
        }
    }

    public void Enforce(string key, int limit, TimeSpan period)
    {
        if (!TryAcquire(key, limit, period)) throw ApiException.TooMany();
    }

    private void Trim(long now)
    {
        foreach (var (k, v) in _windows)
            if (now - v.Start > 3_600_000) _windows.TryRemove(k, out _);
    }
}
