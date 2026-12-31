using Lolitacoding.Nacos.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.ServiceDiscovery;

namespace Lolitacoding.Nacos.Extensions.ServiceDiscovery;

/// <summary>
/// Registers Nacos-backed service discovery with a dependency injection container.
/// </summary>
/// <remarks>
/// This integration requests Naming at host startup. It installs the Nacos provider alongside
/// the configuration and pass-through providers from <c>AddServiceDiscovery</c>.
/// </remarks>
public static class NacosServiceDiscoveryServiceCollectionExtensions
{
    /// <summary>
    /// Adds Nacos service discovery using the configured options.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> is null.</exception>
    /// <remarks>
    /// Use this overload when the options are supplied by configuration binding or another source;
    /// otherwise use the overload that takes a configuration delegate.
    /// </remarks>
    public static IServiceCollection AddNacosServiceDiscovery(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return AddNacosServiceDiscoveryCore(services, configure: null);
    }

    /// <summary>
    /// Adds Nacos service discovery configured through a delegate.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">The delegate that configures service discovery.</param>
    /// <returns>The service collection, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// This overload registers the shared Nacos client and preconnects Naming. Use
    /// <c>AddNacos</c> or another options source to configure the server.
    /// </remarks>
    public static IServiceCollection AddNacosServiceDiscovery(
        this IServiceCollection services,
        Action<NacosServiceDiscoveryOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        return AddNacosServiceDiscoveryCore(services, configure);
    }

    /// <summary>
    /// Performs the shared registration work.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">The optional configuration delegate.</param>
    /// <returns>The service collection.</returns>
    private static IServiceCollection AddNacosServiceDiscoveryCore(
        IServiceCollection services,
        Action<NacosServiceDiscoveryOptions>? configure)
    {
        ArgumentNullException.ThrowIfNull(services);

        OptionsBuilder<NacosServiceDiscoveryOptions> options =
            services.AddOptions<NacosServiceDiscoveryOptions>();

        if (configure is not null)
        {
            options.Configure(configure);
        }

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                IValidateOptions<NacosServiceDiscoveryOptions>,
                NacosServiceDiscoveryOptionsValidator>());

        services.AddNacosHostedService(NacosModules.Naming);

        // Installs the resolution pipeline (the watcher factory, selector and HTTP handler) and
        // the configuration and pass-through providers the Nacos provider sits alongside.
        services.AddServiceDiscovery();

        // TryAddEnumerable keeps a repeated call from registering the provider twice, which would
        // otherwise make every service resolve through two identical providers.
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                IServiceEndpointProviderFactory,
                NacosServiceEndpointProviderFactory>());

        return services;
    }
}
