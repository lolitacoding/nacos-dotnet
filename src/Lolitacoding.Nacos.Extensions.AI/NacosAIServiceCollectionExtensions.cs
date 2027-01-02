using Lolitacoding.Nacos.AI;
using Lolitacoding.Nacos.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Lolitacoding.Nacos.Extensions.AI;

/// <summary>Registers the Microsoft.Extensions.AI adapters for the Nacos AI registry.</summary>
public static class NacosAIServiceCollectionExtensions
{
    /// <summary>Gets the name of the HTTP client used to call discovered MCP servers.</summary>
    /// <remarks>Configure this client to supply MCP credentials, handlers or HTTP timeouts.</remarks>
    public const string McpHttpClientName = "Lolitacoding.Nacos.Extensions.AI.Mcp";

    /// <summary>Registers the shared Nacos client and the MCP session factory.</summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> is null.</exception>
    /// <remarks>
    /// Registration opens no connections. Configure Nacos through <c>AddNacos</c> and explicitly
    /// select <c>NacosModules.AI</c> with <c>AddNacosHostedService</c> if startup should preconnect it.
    /// Each MCP session returned by the factory belongs to its caller.
    /// </remarks>
    public static IServiceCollection AddNacosAI(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddNacos();
        services.AddHttpClient(McpHttpClientName);
        services.TryAddSingleton(sp => new NacosMcpClientFactory(
            sp.GetRequiredService<INacosAIClient>().Mcp,
            sp.GetRequiredService<IHttpClientFactory>(),
            sp.GetService<ILoggerFactory>()));

        return services;
    }
}
