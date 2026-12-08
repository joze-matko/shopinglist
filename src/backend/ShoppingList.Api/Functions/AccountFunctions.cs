using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Options;
using ShoppingList.Api.Application;
using ShoppingList.Api.Contracts;
using ShoppingList.Api.Infrastructure;

namespace ShoppingList.Api.Functions;

public sealed class AccountFunctions(
    Api api, AccountService accounts, Auth.PasskeyService passkeys, PreferencesService preferences, PushSubscriptionService push, AppConfigService config, IOptions<PushOptions> pushOptions)
{
    [Function("Me")]
    public Task<IActionResult> Me([HttpTrigger(AuthorizationLevel.Anonymous, "get", "delete", Route = "me")] HttpRequest req) =>
        api.RunAsync(req, async user =>
        {
            if (HttpMethods.IsGet(req.Method)) return Api.Ok(await accounts.GetMeAsync(user, req.HttpContext.RequestAborted));
            await accounts.DeleteAsync(user, req.HttpContext.RequestAborted);
            return Api.NoContent();
        });

    [Function("MeExport")]
    public Task<IActionResult> Export([HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "me/export")] HttpRequest req) =>
        api.RunAsync(req, async user => Api.Ok(await accounts.ExportAsync(user, req.HttpContext.RequestAborted)), perMinute: 5);

    [Function("Passkeys")]
    public Task<IActionResult> Passkeys([HttpTrigger(AuthorizationLevel.Anonymous, "get", "post", Route = "me/passkeys")] HttpRequest req) =>
        api.RunAsync(req, async user =>
        {
            var ct = req.HttpContext.RequestAborted;
            if (HttpMethods.IsGet(req.Method)) return Api.Ok(await passkeys.ListAsync(user, ct));
            var body = await api.BodyAsync<PasskeyCompleteRequest>(req);
            return Api.Ok(await passkeys.CompleteAddAsync(user, api.RequireAppOrigin(req), body.ChallengeId, body.Credential, body.DeviceName, ct), 201);
        }, perMinute: 20);

    [Function("PasskeyOptions")]
    public Task<IActionResult> PasskeyAddOptions([HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "me/passkeys/options")] HttpRequest req) =>
        api.RunAsync(req, async user => Api.Ok(await passkeys.BeginAddAsync(user, api.RequireAppOrigin(req), req.HttpContext.RequestAborted)), perMinute: 20);

    [Function("Passkey")]
    public Task<IActionResult> PasskeyDelete([HttpTrigger(AuthorizationLevel.Anonymous, "delete", Route = "me/passkeys/{id}")] HttpRequest req, string id) =>
        api.RunAsync(req, async user =>
        {
            await passkeys.DeleteAsync(user, id, req.HttpContext.RequestAborted);
            return Api.NoContent();
        }, perMinute: 20);

    [Function("Preferences")]
    public Task<IActionResult> Preferences([HttpTrigger(AuthorizationLevel.Anonymous, "get", "patch", Route = "preferences")] HttpRequest req) =>
        api.RunAsync(req, async user =>
        {
            if (HttpMethods.IsGet(req.Method)) return Api.Ok(await preferences.GetAsync(user, req.HttpContext.RequestAborted));
            return Api.Ok(await preferences.UpdateAsync(user, await api.BodyAsync<PreferencesPatchDto>(req), req.HttpContext.RequestAborted));
        }, perMinute: 30);

    [Function("PushSubscribe")]
    public Task<IActionResult> Subscribe([HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "push/subscriptions")] HttpRequest req) =>
        api.RunAsync(req, async user =>
        {
            await push.SubscribeAsync(user, await api.BodyAsync<PushSubscribeRequest>(req), req.HttpContext.RequestAborted);
            return Api.NoContent();
        }, perMinute: 10);

    [Function("PushUnsubscribe")]
    public Task<IActionResult> Unsubscribe([HttpTrigger(AuthorizationLevel.Anonymous, "delete", Route = "push/subscriptions/{deviceId}")] HttpRequest req, string deviceId) =>
        api.RunAsync(req, async user =>
        {
            await push.UnsubscribeAsync(user, deviceId, req.HttpContext.RequestAborted);
            return Api.NoContent();
        }, perMinute: 10);

    [Function("PublicConfig")]
    public Task<IActionResult> PublicConfig([HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "config/public")] HttpRequest req) =>
        api.RunAnonymousAsync(req, async () =>
        {
            var (mode, limits) = await config.GetAsync(req.HttpContext.RequestAborted);
            var vapid = pushOptions.Value.Mode == "Disabled" ? "" : pushOptions.Value.VapidPublicKey;
            return Api.Ok(new PublicConfigDto(vapid, mode.ToString(), limits.ActiveListPollSeconds, limits.DashboardPollSeconds));
        }, perMinute: 60);

    /// <summary>Liveness only: reveals no configuration or dependency details.</summary>
    [Function("Health")]
    public IActionResult Health([HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "health")] HttpRequest req) => Api.Ok(new { status = "ok" });
}
