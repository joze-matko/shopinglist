using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using ShoppingList.Api.Application;
using ShoppingList.Api.Contracts;

namespace ShoppingList.Api.Functions;

public sealed class SharingFunctions(Api api, SharingService sharing, HouseholdService households)
{
    [Function("ListMembers")]
    public Task<IActionResult> Members([HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "lists/{listId}/members")] HttpRequest req, string listId) =>
        api.RunAsync(req, async user => Api.Ok(await sharing.GetMembersAsync(user, listId, req.HttpContext.RequestAborted)));

    [Function("ListMember")]
    public Task<IActionResult> Member([HttpTrigger(AuthorizationLevel.Anonymous, "patch", "delete", Route = "lists/{listId}/members/{userId}")] HttpRequest req, string listId, string userId) =>
        api.RunAsync(req, async user =>
        {
            if (HttpMethods.IsDelete(req.Method)) await sharing.RemoveMemberAsync(user, listId, userId, req.HttpContext.RequestAborted);
            else await sharing.ChangeRoleAsync(user, listId, userId, (await api.BodyAsync<ChangeRoleRequest>(req)).Role, req.HttpContext.RequestAborted);
            return Api.NoContent();
        }, perMinute: 30);

    [Function("ListInvitations")]
    public Task<IActionResult> ListInvitations([HttpTrigger(AuthorizationLevel.Anonymous, "get", "post", Route = "lists/{listId}/invitations")] HttpRequest req, string listId) =>
        api.RunAsync(req, async user =>
        {
            if (HttpMethods.IsGet(req.Method)) return Api.Ok(await sharing.ListActiveInvitationsAsync(user, listId, req.HttpContext.RequestAborted));
            var body = await api.BodyAsync<CreateInvitationRequest>(req);
            return Api.Ok(await sharing.CreateListInvitationAsync(user, listId, body.Role, body.RecipientEmail, req.HttpContext.RequestAborted), 201);
        }, perMinute: 20);

    [Function("PendingInvitations")]
    public Task<IActionResult> Pending([HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "invitations/pending")] HttpRequest req) =>
        api.RunAsync(req, async user => Api.Ok(await sharing.ListPendingForMeAsync(user, req.HttpContext.RequestAborted)));

    [Function("PreviewInvitation")]
    public Task<IActionResult> Preview([HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "invitations/preview")] HttpRequest req) =>
        api.RunAsync(req, async user => Api.Ok(await sharing.PreviewAsync(user, (await api.BodyAsync<InvitationRefRequest>(req)).Token, req.HttpContext.RequestAborted)), perMinute: 20);

    [Function("AcceptInvitation")]
    public Task<IActionResult> Accept([HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "invitations/accept")] HttpRequest req) =>
        api.RunAsync(req, async user => Api.Ok(await sharing.AcceptAsync(user, await api.BodyAsync<InvitationRefRequest>(req), req.HttpContext.RequestAborted)), perMinute: 20);

    [Function("RejectInvitation")]
    public Task<IActionResult> Reject([HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "invitations/reject")] HttpRequest req) =>
        api.RunAsync(req, async user =>
        {
            await sharing.RejectAsync(user, await api.BodyAsync<InvitationRefRequest>(req), req.HttpContext.RequestAborted);
            return Api.NoContent();
        }, perMinute: 20);

    [Function("RevokeInvitation")]
    public Task<IActionResult> Revoke([HttpTrigger(AuthorizationLevel.Anonymous, "delete", Route = "invitations/{key}")] HttpRequest req, string key) =>
        api.RunAsync(req, async user =>
        {
            await sharing.RevokeAsync(user, key, req.HttpContext.RequestAborted);
            return Api.NoContent();
        }, perMinute: 30);

    [Function("Households")]
    public Task<IActionResult> Households([HttpTrigger(AuthorizationLevel.Anonymous, "get", "post", Route = "households")] HttpRequest req) =>
        api.RunAsync(req, async user =>
        {
            if (HttpMethods.IsGet(req.Method)) return Api.Ok(await households.ListAsync(user, req.HttpContext.RequestAborted));
            return Api.Ok(await households.CreateAsync(user, (await api.BodyAsync<CreateHouseholdRequest>(req)).Name, req.HttpContext.RequestAborted), 201);
        });

    [Function("Household")]
    public Task<IActionResult> Household([HttpTrigger(AuthorizationLevel.Anonymous, "patch", Route = "households/{householdId}")] HttpRequest req, string householdId) =>
        api.RunAsync(req, async user =>
        {
            await households.RenameAsync(user, householdId, (await api.BodyAsync<RenameHouseholdRequest>(req)).Name, req.HttpContext.RequestAborted);
            return Api.NoContent();
        });

    [Function("HouseholdMember")]
    public Task<IActionResult> HouseholdMember([HttpTrigger(AuthorizationLevel.Anonymous, "delete", Route = "households/{householdId}/members/{userId}")] HttpRequest req, string householdId, string userId) =>
        api.RunAsync(req, async user =>
        {
            await households.RemoveMemberAsync(user, householdId, userId, req.HttpContext.RequestAborted);
            return Api.NoContent();
        });

    [Function("HouseholdInvitations")]
    public Task<IActionResult> HouseholdInvitations([HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "households/{householdId}/invitations")] HttpRequest req, string householdId) =>
        api.RunAsync(req, async user =>
        {
            var body = await api.BodyAsync<CreateInvitationRequest>(req);
            return Api.Ok(await sharing.CreateHouseholdInvitationAsync(user, householdId, body.RecipientEmail, req.HttpContext.RequestAborted), 201);
        }, perMinute: 20);
}
