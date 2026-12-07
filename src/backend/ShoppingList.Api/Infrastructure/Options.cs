namespace ShoppingList.Api.Infrastructure;

public sealed class StorageOptions
{
    /// <summary>Connection string (local/Azurite). When empty, <see cref="AccountName"/> + managed identity is used.</summary>
    public string? ConnectionString { get; set; }
    public string? AccountName { get; set; }
}

public sealed class AuthOptions
{
    /// <summary>Base64-encoded HMAC key (≥ 32 bytes) for access tokens. Store as an app setting / Key Vault reference.</summary>
    public string SigningKey { get; set; } = "";
    public string Issuer { get; set; } = "shoppinglist-api";
    public string Audience { get; set; } = "shoppinglist-app";
    public string GoogleClientId { get; set; } = "";
    public int AccessTokenMinutes { get; set; } = 15;
    public int SessionDays { get; set; } = 60;
    public bool DevAuthEnabled { get; set; }
    /// <summary>None when the API is on a different site than the app (no custom domain); Lax/Strict when same-site.</summary>
    public string CookieSameSite { get; set; } = "None";
    public bool CookieSecure { get; set; } = true;
}

public sealed class AdminOptions
{
    /// <summary>Comma-separated emails that become System Administrators on first sign-in (deployment configuration).</summary>
    public string BootstrapEmails { get; set; } = "";
}

public sealed class CorsOptions
{
    public string AllowedOrigins { get; set; } = "";
    public IReadOnlyList<string> Origins => AllowedOrigins.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

public sealed class PushOptions
{
    /// <summary>WebPush (real delivery), Mock (development/tests: recorded in memory) or Disabled.</summary>
    public string Mode { get; set; } = "WebPush";
    public string VapidPublicKey { get; set; } = "";
    public string VapidPrivateKey { get; set; } = "";
    public string VapidSubject { get; set; } = "mailto:admin@example.com";
    /// <summary>Aggregation window: changes within this period produce one notification.</summary>
    public int AggregationSeconds { get; set; } = 60;
}

public sealed class BackupOptions
{
    public bool Enabled { get; set; }
    public string Container { get; set; } = "backups";
}
