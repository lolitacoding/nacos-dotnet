using Lolitacoding.Nacos.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Lolitacoding.Nacos.AspNetCore;

/// <summary>
/// Registers automatic Nacos service registration with a dependency injection container.
/// </summary>
/// <remarks>
/// Host startup preconnects Naming. Once the Web server is listening, the hosted service
/// registers its bound address and deregisters it during graceful shutdown.
/// </remarks>
public static class NacosServiceRegistrationExtensions
{
    /// <summary>
    /// Adds automatic service registration using the configured options.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> is null.</exception>
    /// <remarks>
    /// Use this overload when the options are supplied by configuration binding or by another
    /// source; otherwise use the overload that takes a configuration delegate.
    /// </remarks>
    public static IServiceCollection AddNacosServiceRegistration(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return AddNacosServiceRegistrationCore(services, configure: null);
    }

    /// <summary>
    /// Adds automatic service registration configured through a delegate.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">The delegate that configures the registration.</param>
    /// <returns>The service collection, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// This overload registers the shared Nacos client and preconnects Naming. Use
    /// <c>AddNacos</c> or another options source to configure the server.
    /// </remarks>
    public static IServiceCollection AddNacosServiceRegistration(
        this IServiceCollection services,
        Action<NacosServiceRegistrationOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        return AddNacosServiceRegistrationCore(services, configure);
    }

    /// <summary>
    /// Performs the shared registration work.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">The optional configuration delegate.</param>
    /// <returns>The service collection.</returns>
    private static IServiceCollection AddNacosServiceRegistrationCore(
        IServiceCollection services,
        Action<NacosServiceRegistrationOptions>? configure)
    {
        OptionsBuilder<NacosServiceRegistrationOptions> registration =
            services.AddOptions<NacosServiceRegistrationOptions>();

        if (configure is not null)
        {
            registration.Configure(configure);
        }

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                IValidateOptions<NacosServiceRegistrationOptions>,
                NacosServiceRegistrationOptionsValidator>());

        services.AddNacosHostedService(NacosModules.Naming);

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IHostedService, NacosServiceRegistrationHostedService>());

        return services;
    }
}
