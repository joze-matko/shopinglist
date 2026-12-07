namespace ShoppingList.Api.Application;

/// <summary>The authenticated caller, resolved once per request.</summary>
public sealed record CurrentUser(string UserId, string SessionId, string DisplayName, string Email, string EmailHash, bool IsAdmin);
