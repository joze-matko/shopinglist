using Google.Apis.Auth;
using Microsoft.Extensions.Options;
using ShoppingList.Api.Infrastructure;

namespace ShoppingList.Api.Auth;

public sealed record ExternalIdentity(string Provider, string Subject, string Email, bool EmailVerified, string Name);

/// <summary>
/// Validates an identity token from an external provider. Implementations exist per provider; Apple and
/// Microsoft (and native mobile flows, which also yield ID tokens) can be added without touching the
/// sign-in logic.
/// </summary>
public interface IExternalIdentityValidator
{
    string Provider { get; }
    Task<ExternalIdentity> ValidateAsync(string token, CancellationToken ct);
}

public sealed class GoogleIdentityValidator(IOptions<AuthOptions> options, TimeProvider clock) : IExternalIdentityValidator
{
    public string Provider => "google";

    public async Task<ExternalIdentity> ValidateAsync(string token, CancellationToken ct)
    {
        var clientId = options.Value.GoogleClientId;
        if (string.IsNullOrWhiteSpace(clientId)) throw ApiException.BadRequest("invalid_token", "Google sign-in is not configured.");
        if (token.Length > 8192) throw ApiException.Unauthorized("invalid_token");
        GoogleJsonWebSignature.Payload payload;
        try
        {
            // Verifies signature (Google JWKS, cached), issuer (accounts.google.com), audience and expiry.
            payload = await GoogleJsonWebSignature.ValidateAsync(token, new GoogleJsonWebSignature.ValidationSettings
            {
                Audience = [clientId],
                IssuedAtClockTolerance = TimeSpan.FromMinutes(2),
                ExpirationTimeClockTolerance = TimeSpan.FromMinutes(1),
                Clock = new ClockAdapter(clock),
            });
        }
        catch (InvalidJwtException)
        {
            throw ApiException.Unauthorized("invalid_token");
        }
        if (string.IsNullOrEmpty(payload.Subject) || string.IsNullOrEmpty(payload.Email)) throw ApiException.Unauthorized("invalid_token");
        return new ExternalIdentity("google", payload.Subject, payload.Email, payload.EmailVerified, payload.Name ?? payload.Email.Split('@')[0]);
    }

    private sealed class ClockAdapter(TimeProvider clock) : Google.Apis.Util.IClock
    {
        public DateTime Now => clock.GetLocalNow().DateTime;
        public DateTime UtcNow => clock.GetUtcNow().UtcDateTime;
    }
}
