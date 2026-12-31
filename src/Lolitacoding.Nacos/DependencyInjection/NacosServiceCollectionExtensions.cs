using Lolitacoding.Nacos.Client;
using Lolitacoding.Nacos.Hosting;
using Lolitacoding.Nacos.Internal;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Lolitacoding.Nacos.Extensions.DependencyInjection;

/// <summary>
/// Registers the Nacos clients with a dependency injection container.
/// </summary>
/// <remarks>
/// Each module opens its own connection on first use. Use <see cref="AddNacosHostedService"/>
/// to preconnect selected modules and <see cref="NacosHealthChecksBuilderExtensions"/> to
/// register readiness checks. The container disposes the shared client at shutdown.
/// </remarks>
public static class NacosServiceCollectionExtensions
{
    /// <summary>
    /// The name of the <see cref="HttpClient"/> used for authentication, address discovery
    /// and HTTP requests to the AI registry.
    /// </summary>
    /// <remarks>
    /// Exposed so an application can attach its own resilience or telemetry handlers to the same
    /// named client without this library knowing about them.
    /// </remarks>
    public const string HttpClientName = "Lolitacoding.Nacos";

    /// <summary>
    /// Adds the Nacos clients, configured through a delegate.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">The delegate that configures the options.</param>
    /// <returns>The service collection, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static IServiceCollection AddNacos(
        this IServiceCollection services,
        Action<NacosOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        services.AddOptions<NacosOptions>().Configure(configure);

        return AddNacosCore(services);
    }

    /// <summary>
    /// Adds the Nacos clients, configured from an <see cref="IConfiguration"/> section.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="section">The configuration section to bind, for example <c>Nacos</c>.</param>
    /// <returns>The service collection, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// The section is read when the options are resolved, including values from later providers.
    /// The mapping is Native AOT compatible. Configure runtime authentication and encryption
    /// providers through a delegate.
    /// </remarks>
    public static IServiceCollection AddNacos(
        this IServiceCollection services,
        IConfigurationSection section)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(section);

        services.AddOptions<NacosOptions>().Configure(options => NacosOptionsBinder.Bind(section, options));

        return AddNacosCore(services);
    }

    /// <summary>
    /// Adds the Nacos clients with no eager configuration.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> is null.</exception>
    /// <remarks>
    /// Intended for a host that configures the options through <see cref="IConfiguration"/> or
    /// another options source. The options are validated when resolved.
    /// </remarks>
    public static IServiceCollection AddNacos(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return AddNacosCore(services);
    }

    /// <summary>Preconnects the selected modules when a generic host starts.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="modules">Modules to connect. The default leaves all modules idle.</param>
    /// <returns>The same service collection.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The selection contains unknown flags.</exception>
    /// <remarks>
    /// Repeated calls combine their selections in one hosted service. A connection failure
    /// stops startup unless <see cref="NacosOptions.Optional"/> enables background recovery.
    /// Startup cancellation ends the host's wait. The shared client owns the connection attempt.
    /// </remarks>
    public static IServiceCollection AddNacosHostedService(
        this IServiceCollection services,
        NacosModules modules = NacosModules.None)
    {
        ArgumentNullException.ThrowIfNull(services);
        NacosClient.ValidateModules(modules);

        services.AddNacos();
        if (modules != NacosModules.None)
        {
            services.Configure<NacosStartupOptions>(options => options.Modules |= modules);
            services.AddHostedService<NacosHostedService>();
        }

        return services;
    }

    /// <summary>
    /// Registers the shared graph that every <c>AddNacos</c> overload needs.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection.</returns>
    private static IServiceCollection AddNacosCore(IServiceCollection services)
    {
        // The validation rules live in the core library so every host integration shares them.
        IHttpClientBuilder http = services.AddHttpClient(HttpClientName);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<NacosOptions>, NacosOptionsValidator>());

        // The clock is registered so tests and hosts can substitute one; the default is the system
        // clock, which is what a production host wants.
        services.TryAddSingleton(TimeProvider.System);

        // Apply the default TLS handler once. A later adapter registration must preserve any
        // custom handler the application has since installed on the named client.
        if (!services.Any(descriptor => !descriptor.IsKeyedService && descriptor.ServiceType == typeof(NacosClient)))
        {
            http.ConfigurePrimaryHttpMessageHandler(sp =>
            {
                NacosTlsOptions tls = sp.GetRequiredService<IOptions<NacosOptions>>().Value.Tls;
                return NacosTlsHandler.CreateHandler(tls) ?? new SocketsHttpHandler();
            });

            services.AddSingleton(sp => NacosClient.CreateForHosting(
                sp.GetRequiredService<IOptions<NacosOptions>>().Value,
                sp.GetRequiredService<IHttpClientFactory>().CreateClient(HttpClientName),
                sp.GetService<ILoggerFactory>(),
                sp.GetService<TimeProvider>()));
        }

        // Every module the client exposes is resolvable on its own, and each one is the instance the
        // shared client holds: a second registration would mean a second connection.
        services.TryAddSingleton(sp => sp.GetRequiredService<NacosClient>().Config);
        services.TryAddSingleton(sp => sp.GetRequiredService<NacosClient>().Naming);
        services.TryAddSingleton(sp => sp.GetRequiredService<NacosClient>().Lock);
        services.TryAddSingleton(sp => sp.GetRequiredService<NacosClient>().AI);

        return services;
    }
}
