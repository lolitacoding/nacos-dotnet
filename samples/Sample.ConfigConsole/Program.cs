using Lolitacoding.Nacos;
using Lolitacoding.Nacos.Extensions.Configuration;
using Lolitacoding.Nacos.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Primitives;

// The Worker publishes its host client's status to the log. The configuration provider
// owns a separate Config connection and signals reloads through IConfiguration.

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

string serverAddress = builder.Configuration["Nacos:ServerAddress"] ?? "http://127.0.0.1:8848";
string dataId = builder.Configuration["Nacos:DataId"] ?? "sample-app.json";

// 1. Register the Nacos clients with the DI container.
builder.Services.AddNacos(options =>
{
    options.ServerAddresses = [serverAddress];
    options.Namespace = "public";
    options.LocalCacheDirectory = Path.Combine(AppContext.BaseDirectory, "nacos-cache");
    options.Optional = true;
});
builder.Services.AddNacosHostedService(NacosModules.Config);
builder.Services.AddHealthChecks().AddNacosHealthCheck(NacosModules.Config);
builder.Services.AddSingleton<IHealthCheckPublisher, StatusPublisher>();

// 2. Layer Nacos configuration on top of the local configuration sources.
//    Values published to Nacos override appsettings.json, and changes trigger
//    IOptionsMonitor/IOptionsSnapshot refresh without restarting the process. The host
//    overload connects the source's diagnostics to the host's logging.
builder.AddNacosConfiguration(options =>
{
    options.Client.ServerAddresses = [serverAddress];
    options.Client.Namespace = "public";
    options.DataIds = [dataId];
    // Keep the application usable when the Nacos server is unreachable at startup.
    options.Client.Optional = true;
});

using IHost host = builder.Build();

IConfiguration configuration = host.Services.GetRequiredService<IConfiguration>();
ILogger<Program> logger = host.Services.GetRequiredService<ILogger<Program>>();

logger.LogInformation("Watching Nacos dataId '{DataId}' on {Server}.", dataId, serverAddress);
logger.LogInformation("Current value: {Value}", configuration[dataId] ?? configuration["App:Greeting"] ?? "(none)");

// Reload tokens fire whenever the underlying Nacos configuration changes.
using IDisposable reload = ChangeToken.OnChange(
    configuration.GetReloadToken,
    () => logger.LogInformation("Configuration reloaded. Greeting = {Greeting}", configuration["App:Greeting"]));

await host.RunAsync();

internal sealed class StatusPublisher(ILogger<StatusPublisher> logger) : IHealthCheckPublisher
{
    public Task PublishAsync(HealthReport report, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach ((string name, HealthReportEntry entry) in report.Entries)
        {
            logger.LogInformation("Health check {Name} reported {Status}. {Detail}", name, entry.Status, entry.Description);
        }

        return Task.CompletedTask;
    }
}
