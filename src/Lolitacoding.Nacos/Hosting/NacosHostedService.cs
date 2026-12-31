using Lolitacoding.Nacos.Client;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Lolitacoding.Nacos.Hosting;

/// <summary>Combines module requests from the application and its adapters.</summary>
internal sealed class NacosStartupOptions
{
    public NacosModules Modules { get; set; }
}

/// <summary>Preconnects selected modules of the container-owned client.</summary>
internal sealed class NacosHostedService(NacosClient client, IOptions<NacosStartupOptions> options) : IHostedService
{
    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken) =>
        client.ConnectModulesAsync(options.Value.Modules, cancellationToken);

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
