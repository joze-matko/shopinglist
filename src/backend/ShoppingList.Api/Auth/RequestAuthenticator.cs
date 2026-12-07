using Microsoft.AspNetCore.Http;
using ShoppingList.Api.Application;
using ShoppingList.Api.Infrastructure;

namespace ShoppingList.Api.Auth;

/// <summary>Resolves the caller from the bearer access token and enforces the account status on every request.</summary>
public sealed class RequestAuthenticator(TokenService tokens, UserStatusCache users)
{
    public async Task<CurrentUser> AuthenticateAsync(HttpRequest request, CancellationToken ct)
    {
        var header = request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.Ordinal)) throw ApiException.Unauthorized();
        var claims = await tokens.ValidateAsync(header["Bearer ".Length..].Trim()) ?? throw ApiException.Unauthorized();
        var user = await users.GetAsync(claims.UserId, ct);
        if (user is null || user.Status is "Deleting") throw ApiException.Unauthorized();
        if (user.Status != "Active") throw ApiException.Forbidden("account_disabled");
        return new CurrentUser(user.UserId, claims.SessionId, user.DisplayName, user.Email, user.EmailHash, user.Role == "SystemAdmin");
    }
}
