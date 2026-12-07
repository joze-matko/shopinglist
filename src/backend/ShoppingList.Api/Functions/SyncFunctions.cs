using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using ShoppingList.Api.Application;
using ShoppingList.Api.Contracts;
using ShoppingList.Api.Infrastructure;
using ShoppingList.Api.Storage;

namespace ShoppingList.Api.Functions;

public sealed class SyncFunctions(Api api, SyncService sync, HistoryService history, ListAccessService access, IMembershipIndexRepository index)
{
    [Function("Sync")]
    public Task<IActionResult> Sync([HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "sync")] HttpRequest req) =>
        api.RunAsync(req, async user => Api.Ok(await sync.SyncAsync(user, await api.BodyAsync<SyncRequestDto>(req), req.HttpContext.RequestAborted)), perMinute: 90);

    /// <summary>Cheap single-list poll: 304 when the client's version is current (ETag = list version).</summary>
    [Function("ListChanges")]
    public Task<IActionResult> Changes([HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "lists/{listId}/changes")] HttpRequest req, string listId) =>
        api.RunAsync(req, async user =>
        {
            Keys.RequireId(listId, "listId");
            var ct = req.HttpContext.RequestAborted;
            long.TryParse(req.Query["since"], out var since);
            var etag = req.Headers.IfNoneMatch.ToString();
            var fav = (await index.GetUserListsAsync(user.UserId, ct)).FirstOrDefault(l => l.RowKey == listId)?.IsFavourite ?? false;
            var change = await sync.BuildListChangeAsync(user, listId, since, fav, null, ct);
            if (change.Status == ChangeStatus.Gone) throw ApiException.NotFound();
            var current = $"W/\"v{change.Version}\"";
            req.HttpContext.Response.Headers.CacheControl = "private, no-cache";
            req.HttpContext.Response.Headers.ETag = current;
            if (etag == current && change.Status == ChangeStatus.Unchanged) return new StatusCodeResult(StatusCodes.Status304NotModified);
            return Api.Ok(change);
        }, perMinute: 240);

    [Function("ProductHistory")]
    public Task<IActionResult> Products([HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "products/history")] HttpRequest req) =>
        api.RunAsync(req, async user =>
        {
            var items = await history.GetProductHistoryAsync(user.UserId, req.HttpContext.RequestAborted);
            var json = Json.Serialize(items);
            var etag = $"W/\"{Hashing.Sha256Hex(json)[..16]}\"";
            req.HttpContext.Response.Headers.CacheControl = "private, no-cache";
            req.HttpContext.Response.Headers.ETag = etag;
            if (req.Headers.IfNoneMatch.ToString() == etag) return new StatusCodeResult(StatusCodes.Status304NotModified);
            return new ContentResult { StatusCode = 200, ContentType = "application/json; charset=utf-8", Content = json };
        });

    [Function("ListTrips")]
    public Task<IActionResult> Trips([HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "lists/{listId}/trips")] HttpRequest req, string listId) =>
        api.RunAsync(req, async user =>
        {
            var acc = await access.RequireAsync(user.UserId, listId, Roles.Viewer, req.HttpContext.RequestAborted);
            var cont = req.Query["continuation"].ToString();
            return Api.Ok(await history.GetTripsAsync(acc.Meta, cont.Length is > 0 and <= 1000 ? cont : null, req.HttpContext.RequestAborted));
        });
}
