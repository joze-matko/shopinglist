using ShoppingList.Api.Contracts;
using ShoppingList.Api.Infrastructure;
using ShoppingList.Api.Storage;

namespace ShoppingList.Api.Application;

public sealed class PushSubscriptionService(IPushSubscriptionRepository subscriptions, AppConfigService config, TimeProvider clock)
{
    /// <summary>
    /// Known Web Push services. Restricting endpoint hosts prevents the server from being used to send
    /// requests to arbitrary URLs (SSRF) when it delivers notifications.
    /// </summary>
    private static readonly string[] AllowedHostSuffixes =
    [
        ".googleapis.com",           // Chrome / Edge (fcm.googleapis.com)
        ".push.services.mozilla.com", // Firefox
        ".notify.windows.com",       // Edge legacy / Windows (WNS)
        ".push.apple.com",           // Safari / iOS web push
    ];

    public static bool IsAllowedEndpoint(string endpoint)
    {
        if (endpoint.Length > 1024 || !Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || !string.IsNullOrEmpty(uri.UserInfo)) return false;
        var host = "." + uri.Host.ToLowerInvariant();
        return AllowedHostSuffixes.Any(s => host.EndsWith(s, StringComparison.Ordinal));
    }

    public async Task SubscribeAsync(CurrentUser user, PushSubscribeRequest r, CancellationToken ct)
    {
        Keys.RequireId(r.DeviceId, "deviceId");
        if (!IsAllowedEndpoint(r.Endpoint)) throw ApiException.BadRequest("invalid_push_endpoint");
        if (string.IsNullOrEmpty(r.P256dh) || r.P256dh.Length > 200 || string.IsNullOrEmpty(r.Auth) || r.Auth.Length > 100) throw ApiException.BadRequest();
        var existing = await subscriptions.ListAsync(user.UserId, ct);
        var limits = await config.LimitsAsync(ct);
        if (existing.All(s => s.RowKey != r.DeviceId) && existing.Count >= limits.PushSubscriptionsPerUser)
        {
            // Replace the oldest device instead of failing: stale browsers are common.
            var oldest = existing.OrderBy(s => s.LastSuccessfulDeliveryAt ?? s.CreatedAt).First();
            await subscriptions.DeleteAsync(user.UserId, oldest.RowKey, ct);
        }
        await subscriptions.UpsertAsync(new PushSubscriptionEntity
        {
            PartitionKey = user.UserId, RowKey = r.DeviceId, Endpoint = r.Endpoint, P256dh = r.P256dh, Auth = r.Auth,
            Platform = r.Platform is "web" or "android" or "ios" ? r.Platform : "web", CreatedAt = clock.GetUtcNow(), Enabled = true,
        }, ct);
    }

    public Task UnsubscribeAsync(CurrentUser user, string deviceId, CancellationToken ct) =>
        subscriptions.DeleteAsync(user.UserId, Keys.RequireId(deviceId, "deviceId"), ct);
}
