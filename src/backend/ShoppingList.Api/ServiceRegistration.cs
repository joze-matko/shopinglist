using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ShoppingList.Api.Application;
using ShoppingList.Api.Auth;
using ShoppingList.Api.Functions;
using ShoppingList.Api.Infrastructure;
using ShoppingList.Api.Notifications;
using ShoppingList.Api.Storage;

namespace ShoppingList.Api;

public static class ServiceRegistration
{
    /// <summary>
    /// Registers all application services. Shared by the Functions host, the tools console and the
    /// integration tests. Services are stateless singletons over thread-safe storage clients.
    /// </summary>
    public static IServiceCollection AddShoppingListServices(this IServiceCollection services, IConfiguration configuration, string environmentName)
    {
        services.AddOptions<StorageOptions>().Bind(configuration.GetSection("Storage"));
        services.AddOptions<AuthOptions>().Bind(configuration.GetSection("Auth"))
            .Validate(o => IsValidSigningKey(o.SigningKey), "Auth:SigningKey must be a base64 value of at least 32 bytes.")
            .Validate(o => o.AccessTokenMinutes is >= 1 and <= 60, "Auth:AccessTokenMinutes must be 1–60.")
            .Validate(o => o.CookieSameSite is "None" or "Lax" or "Strict", "Auth:CookieSameSite must be None, Lax or Strict.")
            .Validate(o => o.CookieSameSite != "None" || o.CookieSecure, "SameSite=None cookies require Auth:CookieSecure=true.")
            .ValidateOnStart();
        services.AddOptions<AdminOptions>().Bind(configuration.GetSection("Admin"));
        services.AddOptions<CorsOptions>().Bind(configuration.GetSection("Cors"));
        services.AddOptions<PushOptions>().Bind(configuration.GetSection("Push"))
            .Validate(o => o.Mode is "WebPush" or "Mock" or "Disabled", "Push:Mode must be WebPush, Mock or Disabled.")
            .Validate(o => o.Mode != "WebPush" || (o.VapidPublicKey.Length > 0 && o.VapidPrivateKey.Length > 0), "Push:Mode=WebPush requires VAPID keys.")
            .ValidateOnStart();
        services.AddOptions<BackupOptions>().Bind(configuration.GetSection("Backup"));

        // Fail fast if development authentication could be active outside a local development setup.
        var devAuth = new DevAuthGuard(
            configuration.GetValue<bool>("Auth:DevAuthEnabled"),
            environmentName,
            configuration["Storage:ConnectionString"],
            Environment.GetEnvironmentVariable("WEBSITE_INSTANCE_ID"));
        services.AddSingleton(devAuth);

        services.AddSingleton(TimeProvider.System);
        services.AddMemoryCache(o => o.SizeLimit = null);
        services.AddSingleton<TableStore>();
        services.AddSingleton<RateLimiter>();

        // Repositories
        services.AddSingleton<IShoppingListRepository, ShoppingListRepository>();
        services.AddSingleton<IUserRepository, UserRepository>();
        services.AddSingleton<IUserIdentityRepository, UserIdentityRepository>();
        services.AddSingleton<ISessionRepository, SessionRepository>();
        services.AddSingleton<IPasskeyRepository, PasskeyRepository>();
        services.AddSingleton<IMembershipIndexRepository, MembershipIndexRepository>();
        services.AddSingleton<IHouseholdRepository, HouseholdRepository>();
        services.AddSingleton<IInvitationRepository, InvitationRepository>();
        services.AddSingleton<IPushSubscriptionRepository, PushSubscriptionRepository>();
        services.AddSingleton<IUserPreferencesRepository, PreferencesRepository>();
        services.AddSingleton<IProductHistoryRepository, ProductHistoryRepository>();
        services.AddSingleton<ITripRepository, TripRepository>();
        services.AddSingleton<IConfigurationRepository, ConfigurationRepository>();
        services.AddSingleton<IMaintenanceRepository, MaintenanceRepository>();

        // Auth
        services.AddSingleton<TokenService>();
        services.AddSingleton<SessionService>();
        services.AddSingleton<UserStatusCache>();
        services.AddSingleton<AuthService>();
        services.AddSingleton<PasskeyService>();
        services.AddSingleton<RequestAuthenticator>();
        services.AddSingleton<IExternalIdentityValidator, GoogleIdentityValidator>();

        // Application
        services.AddSingleton<AppConfigService>();
        services.AddSingleton<ListAccessService>();
        services.AddSingleton<ListWriter>();
        services.AddSingleton<HistoryService>();
        services.AddSingleton<SyncService>();
        services.AddSingleton<SharingService>();
        services.AddSingleton<HouseholdService>();
        services.AddSingleton<PreferencesService>();
        services.AddSingleton<PushSubscriptionService>();
        services.AddSingleton<AccountService>();
        services.AddSingleton<AdminService>();
        services.AddSingleton<MaintenanceService>();
        services.AddSingleton<BackupService>();

        // Notifications
        services.AddSingleton<INotificationQueue, StorageNotificationQueue>();
        services.AddSingleton<NotificationService>();
        services.AddSingleton<MockPushSender>();
        services.AddHttpClient(nameof(WebPushSender), c => c.Timeout = TimeSpan.FromSeconds(15));
        services.AddSingleton<IPushSender>(sp => sp.GetRequiredService<IOptions<PushOptions>>().Value.Mode == "WebPush"
            ? new WebPushSender(sp.GetRequiredService<IOptions<PushOptions>>(), sp.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(WebPushSender)))
            : sp.GetRequiredService<MockPushSender>());

        services.AddSingleton<Functions.Api>();
        return services;
    }

    private static bool IsValidSigningKey(string key)
    {
        try
        {
            return !string.IsNullOrEmpty(key) && Convert.FromBase64String(key).Length >= 32;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
