using Microsoft.Extensions.Hosting;
using ShoppingList.Api.Infrastructure;
using ShoppingList.Api.Storage;

namespace ShoppingList.Api.Auth;

/// <summary>
/// Development sign-in (no Google) is only possible when ALL of these hold:
///  • Auth:DevAuthEnabled = true (explicit opt-in),
///  • the host environment is Development,
///  • storage is the local emulator (Azurite) connection string,
///  • the process is not running on Azure App Service/Functions (WEBSITE_INSTANCE_ID absent).
/// If the flag is set while any other condition fails, the application refuses to start.
/// </summary>
public sealed class DevAuthGuard
{
    public bool Enabled { get; }

    public DevAuthGuard(bool flag, string environmentName, string? storageConnectionString, string? websiteInstanceId)
    {
        if (!flag) return;
        var safe = string.Equals(environmentName, Environments.Development, StringComparison.OrdinalIgnoreCase)
            && TableStore.IsEmulatorConnection(storageConnectionString)
            && string.IsNullOrEmpty(websiteInstanceId);
        if (!safe)
            throw new InvalidOperationException(
                "Auth:DevAuthEnabled is set, but development authentication is only allowed in the Development environment " +
                "with the local storage emulator and outside Azure. Refusing to start.");
        Enabled = true;
    }
}
