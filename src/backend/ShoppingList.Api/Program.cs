using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ShoppingList.Api;
using ShoppingList.Api.Auth;
using ShoppingList.Api.Infrastructure;
using ShoppingList.Api.Storage;

var builder = FunctionsApplication.CreateBuilder(args);
builder.ConfigureFunctionsWebApplication();

builder.Services
    .AddApplicationInsightsTelemetryWorkerService()
    .ConfigureFunctionsApplicationInsights();

builder.Services.AddShoppingListServices(builder.Configuration, builder.Environment.EnvironmentName);

// Local development convenience: create tables/queues in Azurite on startup.
builder.Services.AddHostedService<EmulatorInitializer>();

builder.Build().Run();

namespace ShoppingList.Api
{
    public sealed class EmulatorInitializer(TableStore store, ILogger<EmulatorInitializer> logger) : IHostedService
    {
        public async Task StartAsync(CancellationToken ct)
        {
            if (!store.IsEmulator) return;
            try
            {
                await store.EnsureCreatedAsync(ct);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not initialise the storage emulator (is Azurite running?)");
            }
        }

        public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
    }
}
