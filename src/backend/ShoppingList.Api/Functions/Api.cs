using System.Runtime.CompilerServices;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ShoppingList.Api.Application;
using ShoppingList.Api.Auth;
using ShoppingList.Api.Contracts;
using ShoppingList.Api.Infrastructure;

namespace ShoppingList.Api.Functions;

/// <summary>
/// Cross-cutting HTTP handling for every endpoint: correlation id, CSRF/origin checks, authentication,
/// per-instance rate limiting, bounded JSON bodies and uniform error responses ({code, message, correlationId}).
/// Request bodies, tokens and list contents are never logged.
/// </summary>
public sealed class Api(RequestAuthenticator authenticator, RateLimiter limiter, AppConfigService config, IOptions<CorsOptions> cors, ILogger<Api> logger)
{
    public const string CsrfHeader = "X-Requested-With";
    public const string CsrfValue = "shoppinglist";

    // Each endpoint has its own window (bucket = calling function), so one busy endpoint cannot exhaust a stricter one.
    public Task<IActionResult> RunAsync(HttpRequest req, Func<CurrentUser, Task<IActionResult>> handler, int perMinute = 120, [CallerMemberName] string bucket = "") =>
        ExecuteAsync(req, async () =>
        {
            var user = await authenticator.AuthenticateAsync(req, req.HttpContext.RequestAborted);
            limiter.Enforce($"u:{user.UserId}:{bucket}", perMinute, TimeSpan.FromMinutes(1));
            return await handler(user);
        });

    public Task<IActionResult> RunAnonymousAsync(HttpRequest req, Func<Task<IActionResult>> handler, int perMinute = 30, [CallerMemberName] string bucket = "") =>
        ExecuteAsync(req, async () =>
        {
            limiter.Enforce($"ip:{ClientIp(req)}:{bucket}", perMinute, TimeSpan.FromMinutes(1));
            return await handler();
        });

    private async Task<IActionResult> ExecuteAsync(HttpRequest req, Func<Task<IActionResult>> handler)
    {
        var correlationId = CorrelationId(req);
        req.HttpContext.Response.Headers["X-Correlation-Id"] = correlationId;
        req.HttpContext.Response.Headers["X-Content-Type-Options"] = "nosniff";
        req.HttpContext.Response.Headers.CacheControl = "no-store";
        using var scope = logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId });
        try
        {
            if (!HttpMethods.IsGet(req.Method) && !HttpMethods.IsHead(req.Method)) EnsureCsrf(req);
            return await handler();
        }
        catch (ApiException ex)
        {
            if (ex.Status >= HttpStatusCode.InternalServerError) logger.LogError(ex, "API error {Code}", ex.Code);
            return Error(ex.Status, ex.Code, correlationId);
        }
        catch (Storage.ConcurrencyException)
        {
            return Error(HttpStatusCode.ServiceUnavailable, "busy", correlationId); // transient: clients retry
        }
        catch (JsonException)
        {
            return Error(HttpStatusCode.BadRequest, "invalid_json", correlationId);
        }
        catch (OperationCanceledException) when (req.HttpContext.RequestAborted.IsCancellationRequested)
        {
            return new StatusCodeResult(499);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unhandled error in {Path}", req.Path.Value);
            return Error(HttpStatusCode.InternalServerError, "internal_error", correlationId);
        }
    }

    /// <summary>
    /// State-changing requests must carry a custom header (forces a CORS preflight, so only allowed
    /// origins can send them) and, when present, an allowed Origin.
    /// </summary>
    public void EnsureCsrf(HttpRequest req)
    {
        if (req.Headers[CsrfHeader] != CsrfValue) throw ApiException.Forbidden("csrf_check_failed");
        var origin = req.Headers.Origin.ToString();
        if (origin.Length > 0 && !IsAllowedOrigin(origin, req)) throw ApiException.Forbidden("origin_not_allowed");
    }

    /// <summary>
    /// The calling page's origin, required and allowed (passkeys bind the relying party to it). Same-origin
    /// proxies are not accepted here: the relying party must be an explicitly configured app origin.
    /// </summary>
    public string RequireAppOrigin(HttpRequest req)
    {
        var origin = req.Headers.Origin.ToString();
        if (origin.Length == 0 || !cors.Value.Origins.Contains(origin, StringComparer.OrdinalIgnoreCase)
            || !Uri.TryCreate(origin, UriKind.Absolute, out var o) || o.AbsolutePath != "/" || (o.Scheme != "https" && !o.IsLoopback))
            throw ApiException.Forbidden("origin_not_allowed");
        return origin;
    }

    private bool IsAllowedOrigin(string origin, HttpRequest req)
    {
        if (cors.Value.Origins.Contains(origin, StringComparer.OrdinalIgnoreCase)) return true;
        // Same-origin requests (e.g. through a reverse proxy) are always allowed.
        return Uri.TryCreate(origin, UriKind.Absolute, out var o) && string.Equals(o.Authority, req.Host.Value, StringComparison.OrdinalIgnoreCase);
    }

    private static string CorrelationId(HttpRequest req)
    {
        var incoming = req.Headers["X-Correlation-Id"].ToString();
        return incoming.Length is > 0 and <= 64 && incoming.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') ? incoming : Guid.NewGuid().ToString("N");
    }

    public static string ClientIp(HttpRequest req)
    {
        var forwarded = req.Headers["X-Forwarded-For"].ToString();
        var first = forwarded.Split(',')[0].Trim();
        return first.Length is > 0 and <= 64 ? first : req.HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    }

    public static IActionResult Error(HttpStatusCode status, string code, string? correlationId) =>
        new ContentResult { StatusCode = (int)status, ContentType = "application/json", Content = Json.Serialize(new ErrorDto(code, null, correlationId)) };

    public static IActionResult Ok<T>(T value, int status = 200) =>
        new ContentResult { StatusCode = status, ContentType = "application/json; charset=utf-8", Content = Json.Serialize(value) };

    public static IActionResult NoContent() => new NoContentResult();

    /// <summary>Reads and deserializes a JSON body, rejecting payloads above the configured size limit.</summary>
    public async Task<T> BodyAsync<T>(HttpRequest req) where T : class
    {
        var max = (await config.LimitsAsync(req.HttpContext.RequestAborted)).MaxRequestBytes;
        if (req.ContentLength > max) throw new ApiException(HttpStatusCode.RequestEntityTooLarge, "payload_too_large");
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await req.Body.ReadAsync(chunk, req.HttpContext.RequestAborted)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > max) throw new ApiException(HttpStatusCode.RequestEntityTooLarge, "payload_too_large");
        }
        if (buffer.Length == 0) throw ApiException.BadRequest("invalid_json");
        buffer.Position = 0;
        return await JsonSerializer.DeserializeAsync<T>(buffer, Json.Options, req.HttpContext.RequestAborted) ?? throw ApiException.BadRequest("invalid_json");
    }
}
