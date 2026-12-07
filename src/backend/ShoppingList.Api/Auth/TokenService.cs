using System.Security.Claims;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using ShoppingList.Api.Infrastructure;

namespace ShoppingList.Api.Auth;

public sealed record AccessTokenClaims(string UserId, string SessionId);

/// <summary>Short-lived HS256 access tokens (default 15 minutes). Kept in memory by the client only.</summary>
public sealed class TokenService
{
    private readonly AuthOptions _options;
    private readonly SymmetricSecurityKey _key;
    private readonly JsonWebTokenHandler _handler = new() { MapInboundClaims = false };
    private readonly TimeProvider _clock;

    public TokenService(IOptions<AuthOptions> options, TimeProvider clock)
    {
        _options = options.Value;
        _clock = clock;
        byte[] keyBytes;
        try
        {
            keyBytes = Convert.FromBase64String(_options.SigningKey);
        }
        catch (FormatException)
        {
            throw new InvalidOperationException("Auth:SigningKey must be base64.");
        }
        if (keyBytes.Length < 32) throw new InvalidOperationException("Auth:SigningKey must be at least 32 bytes.");
        _key = new SymmetricSecurityKey(keyBytes);
    }

    public int LifetimeSeconds => _options.AccessTokenMinutes * 60;

    public string Create(string userId, string sessionId)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        return _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = now.AddSeconds(LifetimeSeconds),
            Subject = new ClaimsIdentity([new Claim("sub", userId), new Claim("sid", sessionId)]),
            SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.HmacSha256),
        });
    }

    public async Task<AccessTokenClaims?> ValidateAsync(string token)
    {
        if (token.Length > 4096) return null;
        var result = await _handler.ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = _options.Issuer,
            ValidAudience = _options.Audience,
            IssuerSigningKey = _key,
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ClockSkew = TimeSpan.FromSeconds(30),
            LifetimeValidator = (nbf, exp, _, _) => exp is not null && exp.Value > _clock.GetUtcNow().UtcDateTime.AddSeconds(-30),
        });
        if (!result.IsValid) return null;
        var sub = result.Claims.TryGetValue("sub", out var s) ? s as string : null;
        var sid = result.Claims.TryGetValue("sid", out var d) ? d as string : null;
        return sub is null || sid is null ? null : new AccessTokenClaims(sub, sid);
    }
}
