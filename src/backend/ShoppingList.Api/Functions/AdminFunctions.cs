using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using ShoppingList.Api.Application;
using ShoppingList.Api.Contracts;

namespace ShoppingList.Api.Functions;

/// <summary>System administration ("admin" is a reserved route prefix in Azure Functions, hence "manage").</summary>
public sealed class AdminFunctions(Api api, AdminService admin)
{
    [Function("AdminUsers")]
    public Task<IActionResult> Users([HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "manage/users")] HttpRequest req) =>
        api.RunAsync(req, async user =>
        {
            var cont = req.Query["continuation"].ToString();
            return Api.Ok(await admin.ListUsersAsync(user, cont.Length is > 0 and <= 2000 ? cont : null, req.HttpContext.RequestAborted));
        });

    [Function("AdminUser")]
    public Task<IActionResult> User([HttpTrigger(AuthorizationLevel.Anonymous, "patch", Route = "manage/users/{userId}")] HttpRequest req, string userId) =>
        api.RunAsync(req, async user =>
        {
            await admin.UpdateUserAsync(user, userId, await api.BodyAsync<AdminUserPatch>(req), req.HttpContext.RequestAborted);
            return Api.NoContent();
        });

    [Function("AdminAllowlist")]
    public Task<IActionResult> Allowlist([HttpTrigger(AuthorizationLevel.Anonymous, "get", "post", Route = "manage/allowlist")] HttpRequest req) =>
        api.RunAsync(req, async user =>
        {
            if (HttpMethods.IsGet(req.Method)) return Api.Ok(await admin.GetAllowlistAsync(user, req.HttpContext.RequestAborted));
            return Api.Ok(await admin.AddAllowlistAsync(user, (await api.BodyAsync<AddAllowlistRequest>(req)).Email, req.HttpContext.RequestAborted), 201);
        });

    [Function("AdminAllowlistEntry")]
    public Task<IActionResult> AllowlistEntry([HttpTrigger(AuthorizationLevel.Anonymous, "delete", Route = "manage/allowlist/{id}")] HttpRequest req, string id) =>
        api.RunAsync(req, async user =>
        {
            await admin.RemoveAllowlistAsync(user, id, req.HttpContext.RequestAborted);
            return Api.NoContent();
        });

    [Function("AdminPasskeySetupLink")]
    public Task<IActionResult> PasskeySetupLink([HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "manage/allowlist/{id}/passkey-link")] HttpRequest req, string id) =>
        api.RunAsync(req, async user => Api.Ok(await admin.CreatePasskeySetupLinkAsync(user, id, req.HttpContext.RequestAborted), 201), perMinute: 20);

    [Function("AdminConfiguration")]
    public Task<IActionResult> Configuration([HttpTrigger(AuthorizationLevel.Anonymous, "get", "patch", Route = "manage/configuration")] HttpRequest req) =>
        api.RunAsync(req, async user =>
        {
            if (HttpMethods.IsGet(req.Method)) return Api.Ok(await admin.GetConfigAsync(user, req.HttpContext.RequestAborted));
            return Api.Ok(await admin.UpdateConfigAsync(user, await api.BodyAsync<AdminConfigPatch>(req), req.HttpContext.RequestAborted));
        });

    [Function("AdminStats")]
    public Task<IActionResult> Stats([HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "manage/stats")] HttpRequest req) =>
        api.RunAsync(req, async user => Api.Ok(await admin.GetStatsAsync(user, req.HttpContext.RequestAborted)), perMinute: 10);
}
