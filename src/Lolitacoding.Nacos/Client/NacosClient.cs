using Lolitacoding.Nacos.AI;
using Lolitacoding.Nacos.Config;
using Lolitacoding.Nacos.Locking;
using Lolitacoding.Nacos.Naming;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lolitacoding.Nacos.Client;

/// <summary>
/// The entry point for configuration, service discovery, distributed locks and the AI registry.
/// </summary>
/// <remarks>
/// Share a client across concurrent operations. Each module activates its own transport on demand.
/// Dispose a manually created client at shutdown. A service container owns the client it creates.
/// </remarks>
public sealed class NacosClient : IAsyncDisposable, IDisposable
{
    private readonly NacosClientFactory _factory;

    internal NacosClient(NacosClientFactory factory) => _factory = factory;

    /// <summary>Gets the configuration centre client.</summary>
    public INacosConfigClient Config => _factory.Config;

    /// <summary>Gets the service registration and discovery client.</summary>
    public INacosNamingClient Naming => _factory.Naming;

    /// <summary>Gets the distributed lock client.</summary>
    public INacosLockClient Lock => _factory.Lock;

    /// <summary>Gets the AI registry client.</summary>
    public INacosAIClient AI => _factory.AI;

    /// <summary>
    /// Creates a client from the supplied options.
    /// </summary>
    /// <param name="options">The options to use.</param>
    /// <param name="httpClient">
    /// The HTTP client used for authentication, address discovery and AI HTTP requests.
    /// A supplied client remains owned by the caller. Otherwise Nacos creates and disposes one.
    /// </param>
    /// <param name="loggerFactory">
    /// The logger factory, or <see langword="null"/> to discard logs.
    /// </param>
    /// <param name="timeProvider">
    /// The clock and timer source, or <see langword="null"/> for the system clock.
    /// </param>
    /// <returns>The created client, which has not yet connected.</returns>
    /// <exception cref="NacosConfigurationException">The options are not usable.</exception>
    /// <remarks>
    /// Construction, module resolution and status queries are local. To warm up specific modules
    /// before first use, call <see cref="ConnectModulesAsync"/>.
    /// </remarks>
    public static NacosClient Create(
        NacosOptions options,
        HttpClient? httpClient = null,
        ILoggerFactory? loggerFactory = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(options);

        return new NacosClient(NacosClientFactory.Create(
            options,
            httpClient,
            channelFactory: null,
            timeProvider,
            loggerFactory ?? NullLoggerFactory.Instance));
    }

    internal static NacosClient CreateForHosting(
        NacosOptions options, HttpClient httpClient, ILoggerFactory? loggerFactory, TimeProvider? timeProvider) =>
        new(NacosClientFactory.Create(options, httpClient, channelFactory: null, timeProvider,
            loggerFactory ?? NullLoggerFactory.Instance, ownsHttpClient: true));

    /// <summary>Preconnects both Config and Naming, preserving the original explicit startup behavior.</summary>
    /// <param name="ct">Cancels this caller's wait.</param>
    /// <returns>The initial connection attempts for both modules.</returns>
    public Task ConnectAsync(CancellationToken ct = default) => _factory.ConnectAsync(ct);

    /// <summary>Preconnects the selected module transports concurrently.</summary>
    /// <param name="modules">A combination of modules. <see cref="NacosModules.None"/> skips startup.</param>
    /// <param name="ct">Cancels only this wait. Other callers share the same initialization.</param>
    /// <returns>A task that completes after the selected startup attempts.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Unknown flags were supplied.</exception>
    /// <exception cref="NacosConnectionException">A required module failed to connect.</exception>
    /// <remarks>
    /// <see cref="NacosOptions.Optional"/> allows recovery in the background after a connection failure.
    /// An AI selection skips preconnection when Prompt, MCP and Agent all use HTTP.
    /// </remarks>
    public Task ConnectModulesAsync(NacosModules modules, CancellationToken ct = default) =>
        _factory.ConnectAsync(modules, ct);

    internal static void ValidateModules(NacosModules modules)
    {
        const NacosModules known = NacosModules.Config | NacosModules.Naming | NacosModules.Lock | NacosModules.AI;
        if ((modules & ~known) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(modules), modules, "Unknown Nacos module flags.");
        }
    }

    /// <summary>Reads one module's local connection state without initiating any network activity.</summary>
    /// <param name="module">Exactly one of Config, Naming or Lock.</param>
    /// <returns><see cref="NacosServerStatus.Down"/> before activation and while disconnected.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The selection is empty, combined or unsupported.</exception>
    public NacosServerStatus GetServerStatus(NacosModules module) => _factory.GetServerStatus(module);

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    /// <summary>
    /// Releases the client synchronously.
    /// </summary>
    /// <remarks>
    /// Synchronous container shutdown waits for the same cleanup as <see cref="DisposeAsync"/>.
    /// Prefer asynchronous disposal when endpoint removal may require network I/O.
    /// </remarks>
    void IDisposable.Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();
}
