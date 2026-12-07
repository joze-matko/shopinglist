using System.Collections.Concurrent;
using System.Net;
using Lib.Net.Http.WebPush;
using Lib.Net.Http.WebPush.Authentication;
using Microsoft.Extensions.Options;
using ShoppingList.Api.Infrastructure;
using ShoppingList.Api.Storage;

namespace ShoppingList.Api.Notifications;

public enum PushResult { Delivered, Gone, Failed }

public sealed record PushPayload(string Title, string Body, string Url, string? ListId, string Type, string Tag);

public interface IPushSender
{
    Task<PushResult> SendAsync(PushSubscriptionEntity subscription, PushPayload payload, CancellationToken ct);
}

/// <summary>Standard Web Push (RFC 8030/8291) with VAPID (RFC 8292). No third-party notification service.</summary>
public sealed class WebPushSender : IPushSender
{
    private readonly PushServiceClient _client;

    public WebPushSender(IOptions<PushOptions> options, HttpClient http)
    {
        var o = options.Value;
        _client = new PushServiceClient(http)
        {
            DefaultAuthentication = new VapidAuthentication(o.VapidPublicKey, o.VapidPrivateKey) { Subject = o.VapidSubject },
            DefaultTimeToLive = 60 * 60 * 12,
        };
    }

    public async Task<PushResult> SendAsync(PushSubscriptionEntity s, PushPayload payload, CancellationToken ct)
    {
        var subscription = new PushSubscription { Endpoint = s.Endpoint };
        subscription.SetKey(PushEncryptionKeyName.P256DH, s.P256dh);
        subscription.SetKey(PushEncryptionKeyName.Auth, s.Auth);
        var message = new PushMessage(Json.Serialize(payload)) { Topic = payload.Tag.Length <= 32 ? payload.Tag : null, Urgency = PushMessageUrgency.Normal };
        try
        {
            await _client.RequestPushMessageDeliveryAsync(subscription, message, ct);
            return PushResult.Delivered;
        }
        catch (PushServiceClientException ex) when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
        {
            return PushResult.Gone; // subscription expired or revoked
        }
        catch (PushServiceClientException)
        {
            return PushResult.Failed;
        }
        catch (HttpRequestException)
        {
            return PushResult.Failed;
        }
    }
}

/// <summary>Development/test sender: records messages in memory, never calls the network.</summary>
public sealed class MockPushSender : IPushSender
{
    public ConcurrentQueue<(string UserId, string DeviceId, PushPayload Payload)> Sent { get; } = new();

    public Task<PushResult> SendAsync(PushSubscriptionEntity s, PushPayload payload, CancellationToken ct)
    {
        Sent.Enqueue((s.PartitionKey, s.RowKey, payload));
        if (Sent.Count > 1000) Sent.TryDequeue(out _);
        return Task.FromResult(PushResult.Delivered);
    }
}
