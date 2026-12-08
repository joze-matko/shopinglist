using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Options;
using ShoppingList.Api.Auth;
using ShoppingList.Api.Contracts;
using ShoppingList.Api.Infrastructure;
using ShoppingList.Api.Storage;

namespace ShoppingList.Api.Functions;

/// <summary>
/// Session endpoints. The refresh token lives only in an HttpOnly cookie scoped to /api/auth; the
/// short-lived access token is returned in the body and kept in memory by the client.
/// </summary>
public sealed class AuthFunctions(
    Api api,
    IExternalIdentityValidator google,
    AuthService auth,
    SessionService sessions,
    PasskeyService passkeys,
    TokenService tokens,
    UserStatusCache users,
    IUserPreferencesRepository prefs,
    DevAuthGuard devAuth,
    IOptions<AuthOptions> options,
    TimeProvider clock)
{
    public const string CookieName = "sl_refresh";

    [Function("AuthGoogle")]
    public Task<IActionResult> Google([HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "auth/google")] HttpRequest req) =>
        api.RunAnonymousAsync(req, async () =>
        {
            var body = await api.BodyAsync<GoogleSignInRequest>(req);
            if (string.IsNullOrEmpty(body.IdToken)) throw ApiException.BadRequest();
            var identity = await google.ValidateAsync(body.IdToken, req.HttpContext.RequestAborted);
            var user = await auth.SignInAsync(identity, body.InvitationToken, req.HttpContext.RequestAborted);
            return await StartSessionAsync(req, user);
        }, perMinute: 20);

    [Function("AuthDev")]
    public Task<IActionResult> Dev([HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "auth/dev")] HttpRequest req) =>
        api.RunAnonymousAsync(req, async () =>
        {
            if (!devAuth.Enabled) throw ApiException.NotFound();
            var body = await api.BodyAsync<DevSignInRequest>(req);
            var email = Hashing.NormalizeEmail(body.Email ?? "");
            if (!System.Net.Mail.MailAddress.TryCreate(email, out _)) throw ApiException.BadRequest("invalid_email");
            var name = TextNormalizer.Clean(body.DisplayName, 60);
            var identity = new ExternalIdentity("dev", email, email, true, name.Length > 0 ? name : email.Split('@')[0]);
            var user = await auth.SignInAsync(identity, null, req.HttpContext.RequestAborted);
            return await StartSessionAsync(req, user);
        }, perMinute: 60);

    [Function("AuthPasskeyOptions")]
    public Task<IActionResult> PasskeyOptions([HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "auth/passkey/options")] HttpRequest req) =>
        api.RunAnonymousAsync(req, async () => Api.Ok(await passkeys.BeginSignInAsync(api.RequireAppOrigin(req), req.HttpContext.RequestAborted)), perMinute: 30);

    [Function("AuthPasskey")]
    public Task<IActionResult> Passkey([HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "auth/passkey")] HttpRequest req) =>
        api.RunAnonymousAsync(req, async () =>
        {
            var origin = api.RequireAppOrigin(req);
            var body = await api.BodyAsync<PasskeyCompleteRequest>(req);
            var user = await passkeys.CompleteSignInAsync(origin, body.ChallengeId, body.Credential, req.HttpContext.RequestAborted);
            return await StartSessionAsync(req, user);
        }, perMinute: 30);

    [Function("AuthPasskeySetupCheck")]
    public Task<IActionResult> PasskeySetupCheck([HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "auth/passkey/setup/check")] HttpRequest req) =>
        api.RunAnonymousAsync(req, async () =>
            Api.Ok(await passkeys.CheckSetupAsync((await api.BodyAsync<PasskeySetupRequest>(req)).Token, req.HttpContext.RequestAborted)), perMinute: 30);

    [Function("AuthPasskeySetupOptions")]
    public Task<IActionResult> PasskeySetupOptions([HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "auth/passkey/setup/options")] HttpRequest req) =>
        api.RunAnonymousAsync(req, async () =>
        {
            var origin = api.RequireAppOrigin(req);
            var body = await api.BodyAsync<PasskeySetupRequest>(req);
            return Api.Ok(await passkeys.BeginRegistrationAsync(origin, body.Token, body.DisplayName, req.HttpContext.RequestAborted));
        }, perMinute: 30);

    [Function("AuthPasskeySetup")]
    public Task<IActionResult> PasskeySetup([HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "auth/passkey/setup")] HttpRequest req) =>
        api.RunAnonymousAsync(req, async () =>
        {
            var origin = api.RequireAppOrigin(req);
            var body = await api.BodyAsync<PasskeyCompleteRequest>(req);
            var user = await passkeys.CompleteRegistrationAsync(origin, body.ChallengeId, body.Credential, body.DeviceName, req.HttpContext.RequestAborted);
            return await StartSessionAsync(req, user);
        }, perMinute: 30);

    [Function("AuthRefresh")]
    public Task<IActionResult> Refresh([HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "auth/refresh")] HttpRequest req) =>
        api.RunAnonymousAsync(req, async () =>
        {
            var ct = req.HttpContext.RequestAborted;
            var result = await sessions.RefreshAsync(req.Cookies[CookieName], ct);
            if (result is null)
            {
                ClearCookie(req);
                throw ApiException.Unauthorized("session_expired");
            }
            var user = await users.GetAsync(result.UserId, ct);
            if (user is null || user.Status != "Active")
            {
                await sessions.RevokeAllAsync(result.UserId, ct);
                ClearCookie(req);
                throw ApiException.Forbidden("account_disabled");
            }
            if (result.NewRefreshToken is not null) SetCookie(req, result.NewRefreshToken);
            return Api.Ok(new SessionDto(tokens.Create(user.UserId, result.SessionId), tokens.LifetimeSeconds, await ToAccountAsync(user, ct)));
        }, perMinute: 60);

    [Function("AuthLogout")]
    public Task<IActionResult> Logout([HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "auth/logout")] HttpRequest req) =>
        api.RunAnonymousAsync(req, async () =>
        {
            await sessions.RevokeAsync(req.Cookies[CookieName], req.HttpContext.RequestAborted);
            ClearCookie(req);
            return Api.NoContent();
        });

    private async Task<IActionResult> StartSessionAsync(HttpRequest req, UserEntity user)
    {
        var device = req.Headers.UserAgent.ToString();
        var refresh = await sessions.CreateAsync(user.UserId, device.Length > 0 ? device : null, req.HttpContext.RequestAborted);
        SetCookie(req, refresh);
        var sessionId = SessionService.Parse(refresh)!.Value.SessionId;
        return Api.Ok(new SessionDto(tokens.Create(user.UserId, sessionId), tokens.LifetimeSeconds, await ToAccountAsync(user, req.HttpContext.RequestAborted)));
    }

    private async Task<AccountDto> ToAccountAsync(UserEntity user, CancellationToken ct)
    {
        var language = user.PreferredLanguage ?? (await prefs.GetAsync(user.UserId, ct))?.PreferredLanguage;
        return new AccountDto(user.UserId, user.DisplayName, user.Email, user.Role == "SystemAdmin", language);
    }

    private CookieOptions CookieOptions() => new()
    {
        HttpOnly = true,
        Secure = options.Value.CookieSecure,
        SameSite = options.Value.CookieSameSite switch { "Strict" => SameSiteMode.Strict, "Lax" => SameSiteMode.Lax, _ => SameSiteMode.None },
        Path = "/api/auth",
        Expires = clock.GetUtcNow().AddDays(options.Value.SessionDays),
        IsEssential = true,
    };

    private void SetCookie(HttpRequest req, string value) => req.HttpContext.Response.Cookies.Append(CookieName, value, CookieOptions());

    private void ClearCookie(HttpRequest req)
    {
        var o = CookieOptions();
        o.Expires = DateTimeOffset.UnixEpoch;
        req.HttpContext.Response.Cookies.Append(CookieName, "", o);
    }
}
