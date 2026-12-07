using System.Net;

namespace ShoppingList.Api.Infrastructure;

/// <summary>Expected, client-facing error. Mapped to a JSON error body with a stable <see cref="Code"/>.</summary>
public sealed class ApiException(HttpStatusCode status, string code, string? message = null) : Exception(message ?? code)
{
    public HttpStatusCode Status { get; } = status;
    public string Code { get; } = code;

    public static ApiException BadRequest(string code = "validation_failed", string? message = null) => new(HttpStatusCode.BadRequest, code, message);
    public static ApiException Unauthorized(string code = "not_authenticated") => new(HttpStatusCode.Unauthorized, code);
    public static ApiException Forbidden(string code = "forbidden") => new(HttpStatusCode.Forbidden, code);
    public static ApiException NotFound(string code = "not_found") => new(HttpStatusCode.NotFound, code);
    public static ApiException Conflict(string code = "conflict") => new(HttpStatusCode.Conflict, code);
    public static ApiException Limit(string code = "limit_reached") => new(HttpStatusCode.UnprocessableEntity, code);
    public static ApiException TooMany() => new(HttpStatusCode.TooManyRequests, "rate_limited");
}
