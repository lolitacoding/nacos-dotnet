using Lolitacoding.Nacos.AI;
using Lolitacoding.Nacos.Auth;
using Lolitacoding.Nacos.Config;
using Lolitacoding.Nacos.Internal;
using Lolitacoding.Nacos.Locking;
using Lolitacoding.Nacos.Naming;
using Lolitacoding.Nacos.Protocol.Messages;
using Lolitacoding.Nacos.Transport;
using Microsoft.Extensions.Logging;

namespace Lolitacoding.Nacos.Client;

/// <summary>
/// Assembles one lazy transport per module over a shared address list, HTTP client and auth provider.
/// </summary>
internal sealed class NacosClientFactory : IAsyncDisposable
{
    private readonly NacosOptions _options;
    private readonly NacosLazyModuleConnection _configConnection;
    private readonly NacosLazyModuleConnection _namingConnection;
    private readonly NacosConfigClient _config;
    private readonly NacosNamingClient _naming;
    private readonly NacosLockClient _lock;
    private readonly NacosAIClient _ai;
    private readonly NacosEndpointServerListProvider? _endpointProvider;
    private readonly ILogger<NacosClientFactory> _logger;

    private readonly HttpClient? _ownedHttpClient;
    private readonly INacosAuthProvider? _ownedAuthProvider;
    private readonly NacosBackgroundTasks _pushes;
    private readonly Lazy<Task> _disposal;
    private volatile bool _disposed;

    private NacosClientFactory(
        NacosOptions options,
        NacosLazyModuleConnection configConnection,
        NacosLazyModuleConnection namingConnection,
        NacosConfigClient config,
        NacosNamingClient naming,
        NacosLockClient @lock,
        NacosAIClient ai,
        NacosEndpointServerListProvider? endpointProvider,
        HttpClient? ownedHttpClient,
        INacosAuthProvider? ownedAuthProvider,
        ILogger<NacosClientFactory> logger)
    {
        _options = options;
        _configConnection = configConnection;
        _namingConnection = namingConnection;
        _config = config;
        _naming = naming;
        _lock = @lock;
        _ai = ai;
        _endpointProvider = endpointProvider;
        _ownedHttpClient = ownedHttpClient;
        _ownedAuthProvider = ownedAuthProvider;
        _pushes = new NacosBackgroundTasks(logger);
        _disposal = new Lazy<Task>(DisposeCoreAsync);
        _logger = logger;
    }

    /// <summary>Gets the configuration client.</summary>
    public INacosConfigClient Config => _config;

    /// <summary>Gets the naming client.</summary>
    public INacosNamingClient Naming => _naming;

    /// <summary>Gets the distributed lock client.</summary>
    public INacosLockClient Lock => _lock;

    /// <summary>Gets the AI registry client.</summary>
    public INacosAIClient AI => _ai;

    /// <summary>
    /// Creates the clients and their per-module connections.
    /// </summary>
    /// <param name="options">The client options.</param>
    /// <param name="httpClient">
    /// The HTTP client used for authentication, or <see langword="null"/> to create one.
    /// </param>
    /// <param name="channelFactory">
    /// The channel factory, or <see langword="null"/> to use real gRPC channels.
    /// </param>
    /// <param name="timeProvider">The clock, or <see langword="null"/> for the system clock.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="random">The random source, for deterministic tests.</param>
    /// <param name="ownsHttpClient">Whether a supplied HTTP client was created by the DI factory.</param>
    /// <returns>The assembled clients.</returns>
    public static NacosClientFactory Create(
        NacosOptions options,
        HttpClient? httpClient,
        INacosChannelFactory? channelFactory,
        TimeProvider? timeProvider,
        ILoggerFactory loggerFactory,
        Random? random = null,
        bool ownsHttpClient = false)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(loggerFactory);

        HttpClient? ownedHttpClient = ownsHttpClient ? httpClient : null;
        INacosAuthProvider? ownedAuthProvider = null;
        try
        {
            options.Validate();
            options = options.Snapshot();
            if (httpClient is null)
            {
                ownedHttpClient = httpClient = CreateHttpClient(options.Tls);
            }

            return Assemble(options, httpClient, ownedHttpClient, channelFactory,
                timeProvider ?? TimeProvider.System, loggerFactory, random, out ownedAuthProvider);
        }
        catch
        {
            // Module construction has not started any requests yet.
            ownedAuthProvider?.Dispose();
            ownedHttpClient?.Dispose();
            throw;
        }
    }

    private static NacosClientFactory Assemble(
        NacosOptions options,
        HttpClient client,
        HttpClient? ownedHttpClient,
        INacosChannelFactory? channelFactory,
        TimeProvider clock,
        ILoggerFactory loggerFactory,
        Random? random,
        out INacosAuthProvider? ownedAuthProvider)
    {
        // An address server replaces the configured addresses rather than adding to them: the
        // published list is the authority on which nodes exist, so a client that has one does not
        // also dial servers from configuration.
        NacosServerList servers;
        NacosEndpointServerListProvider? endpointProvider = null;

        if (options.HasEndpoint)
        {
            if (options.ServerAddresses.Count > 0)
            {
                NacosTransportLog.EndpointOverridesServers(
                    loggerFactory.CreateLogger("Lolitacoding.Nacos.AddressServer"),
                    options.Endpoint!,
                    options.ServerAddresses.Count);
            }

            servers = new NacosServerList(
                [],
                isDynamic: true,
                source: NacosEndpointServerListProvider.BuildAddressServerUri(options).AbsoluteUri);

            endpointProvider = new NacosEndpointServerListProvider(
                options,
                servers,
                client,
                clock,
                loggerFactory.CreateLogger<NacosEndpointServerListProvider>());

            // Both gRPC and HTTP wait for addresses on first use. Resolving services stays local.
            servers.StartPolling = endpointProvider.Start;
        }
        else
        {
            servers = new NacosServerList(
                NacosServerAddress.ParseAll(
                    options.ServerAddresses,
                    options.ContextPath,
                    options.GrpcPortOffset));
        }

        INacosAuthProvider authProvider = NacosAuthProviderFactory.Create(
            options, servers, client, clock, loggerFactory.CreateLogger("Lolitacoding.Nacos.Auth"), random);
        ownedAuthProvider = options.AuthProvider is null ? authProvider : null;

        // One channel factory is shared so a test substitute sees every module, and one auth
        // provider is shared so all connections present the same access token.
        INacosChannelFactory channels =
            channelFactory ?? new GrpcNacosChannelFactory(options.RequestTimeout, options.Tls);

        var configConnection = new NacosLazyModuleConnection(
            options,
            NacosConnectionModule.Config,
            servers,
            channels,
            clock,
            loggerFactory.CreateLogger<NacosGrpcConnection>(),
            random,
            authProvider);

        var namingConnection = new NacosLazyModuleConnection(
            options,
            NacosConnectionModule.Naming,
            servers,
            channels,
            clock,
            loggerFactory.CreateLogger<NacosGrpcConnection>(),
            random,
            authProvider);

        NacosConfigSnapshotStore? configSnapshots = CreateConfigSnapshotStore(options, loggerFactory);
        NacosServiceSnapshotStore? namingSnapshots = CreateServiceSnapshotStore(options, loggerFactory);
        NacosAISnapshotStore? aiSnapshots = CreateAISnapshotStore(options, loggerFactory);

        var config = new NacosConfigClient(
            options,
            configConnection,
            clock,
            loggerFactory.CreateLogger<NacosConfigClient>(),
            configSnapshots);

        var naming = new NacosNamingClient(
            options,
            namingConnection,
            clock,
            loggerFactory.CreateLogger<NacosNamingClient>(),
            namingSnapshots);

        var @lock = new NacosLockClient(
            options,
            servers,
            channels,
            clock,
            loggerFactory,
            random,
            authProvider);

        var ai = new NacosAIClient(
            options,
            servers,
            channels,
            client,
            clock,
            loggerFactory,
            random,
            authProvider,
            aiSnapshots);

        var factory = new NacosClientFactory(
            options, configConnection, namingConnection, config, naming, @lock, ai, endpointProvider, ownedHttpClient,
            ownedAuthProvider, loggerFactory.CreateLogger<NacosClientFactory>());

        // Domain pushes arrive on the connection of the module that owns them; routing them here
        // is what turns a transport-level stream into feature-level notifications.
        configConnection.ServerRequestReceived += factory.OnConfigServerRequestAsync;
        namingConnection.ServerRequestReceived += factory.OnNamingServerRequestAsync;

        return factory;
    }

    public Task ConnectAsync(CancellationToken ct = default) =>
        ConnectAsync(NacosModules.Config | NacosModules.Naming, ct);

    public Task ConnectAsync(NacosModules modules, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        NacosClient.ValidateModules(modules);
        ct.ThrowIfCancellationRequested();

        var attempts = new List<Task>(4);
        if (modules.HasFlag(NacosModules.Config))
        {
            attempts.Add(_configConnection.ConnectAsync(ct));
        }

        if (modules.HasFlag(NacosModules.Naming))
        {
            attempts.Add(_namingConnection.ConnectAsync(ct));
        }

        if (modules.HasFlag(NacosModules.Lock))
        {
            attempts.Add(_lock.ConnectAsync(ct));
        }

        NacosAIOptions ai = _options.AI;
        if (modules.HasFlag(NacosModules.AI) &&
            (ai.ResolveTransport(ai.PromptTransportMode) != NacosAITransportMode.Http ||
             ai.ResolveTransport(ai.McpTransportMode) != NacosAITransportMode.Http ||
             ai.ResolveTransport(ai.AgentTransportMode) != NacosAITransportMode.Http))
        {
            attempts.Add(_ai.ConnectAsync(ct));
        }

        return Task.WhenAll(attempts);
    }

    internal NacosServerStatus GetServerStatus(NacosModules module) => module switch
    {
        NacosModules.Config => _config.ServerStatus,
        NacosModules.Naming => _naming.ServerStatus,
        NacosModules.Lock => _lock.ServerStatus,
        _ => throw new ArgumentOutOfRangeException(nameof(module), module,
            "Select one module with a local connection state (Config, Naming or Lock)."),
    };

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        Task disposal = _disposal.Value;
        // A listener may synchronously reload its configuration root, which retires this client.
        // Shutdown joins that very callback, so only its own wait must be skipped.
        return _config.IsDeliveringChange && !disposal.IsCompleted ? ValueTask.CompletedTask : new(disposal);
    }

    private async Task DisposeCoreAsync()
    {
        _disposed = true;
        try
        {
            // Cancel all pending handshakes before waiting for any one module to drain.
            await Task.WhenAll(
                _pushes.StopAsync(),
                _config.StopAsync(),
                _naming.DisposeAsync().AsTask(),
                _lock.DisposeAsync().AsTask(),
                _ai.DisposeAsync().AsTask(),
                _endpointProvider?.DisposeAsync().AsTask() ?? Task.CompletedTask).ConfigureAwait(false);
        }
        finally
        {
            try
            {
                if (_ownedAuthProvider is IAsyncDisposable asyncProvider)
                {
                    await asyncProvider.DisposeAsync().ConfigureAwait(false);
                }
                else
                {
                    _ownedAuthProvider?.Dispose();
                }
            }
            finally
            {
                _ownedHttpClient?.Dispose();
            }
        }
    }

    /// <summary>
    /// Routes a server push that arrived on the configuration connection.
    /// </summary>
    /// <param name="request">The pushed request.</param>
    /// <param name="ct">A token that cancels the work.</param>
    /// <returns>The response the server expects, or <see langword="null"/> when none is due.</returns>
    private async Task<NacosResponse?> OnConfigServerRequestAsync(
        NacosRequest request,
        CancellationToken ct)
    {
        switch (request)
        {
            case ConfigChangeNotifyRequest notification:
                // The push is answered before the content is fetched. The server only needs to
                // know the client received the notification, and holding the acknowledgement until
                // after a round trip would delay every other message on the stream.
                _pushes.Run(() => FetchChangedConfigAsync(notification, ct));
                return new ConfigChangeNotifyResponse { RequestId = notification.RequestId };

            case ConfigFuzzyWatchSyncRequest sync:
                // A diff only updates local state, so it is applied inline: it writes to channels
                // and never blocks, which keeps the acknowledgement immediate.
                _config.OnFuzzyWatchSync(sync);
                return new ConfigFuzzyWatchSyncResponse { RequestId = sync.RequestId };

            case ConfigFuzzyWatchChangeNotifyRequest change:
                _config.OnFuzzyWatchChange(change);
                return new ConfigFuzzyWatchChangeNotifyResponse { RequestId = change.RequestId };

            case ClientConfigMetricRequest metrics:
                // The requested values are read from the snapshot, so the answer is awaited. The
                // server is blocked on this reply, so there is no other work on this stream to
                // keep flowing while it is built.
                return await _config.GetClientMetricsAsync(metrics, ct).ConfigureAwait(false);

            default:
                return null;
        }
    }

    /// <summary>
    /// Routes a server push that arrived on the naming connection.
    /// </summary>
    /// <param name="request">The pushed request.</param>
    /// <param name="ct">A token that cancels the work.</param>
    /// <returns>The response the server expects, or <see langword="null"/> when none is due.</returns>
    private Task<NacosResponse?> OnNamingServerRequestAsync(NacosRequest request, CancellationToken ct)
    {
        switch (request)
        {
            case NotifySubscriberRequest notification:
                // Unlike a configuration change this push carries the complete instance list, so
                // it is applied straight away and acknowledged. The client serialises applications
                // per service, so the task cannot reorder two pushes for the same service, and the
                // acknowledgement does not wait for a snapshot write on disk.
                _pushes.Run(() => ApplyServiceChangeAsync(notification, ct));
                return Task.FromResult<NacosResponse?>(
                    new NotifySubscriberResponse { RequestId = notification.RequestId });

            case NamingFuzzyWatchSyncRequest sync:
                // A diff only updates local state, so it is applied inline: it writes to channels
                // and never blocks, which keeps the acknowledgement immediate.
                _naming.OnFuzzyWatchSync(sync);
                return Task.FromResult<NacosResponse?>(
                    new NamingFuzzyWatchChangeNotifyResponse { RequestId = sync.RequestId });

            case NamingFuzzyWatchChangeNotifyRequest change:
                _naming.OnFuzzyWatchChange(change);
                return Task.FromResult<NacosResponse?>(
                    new NamingFuzzyWatchChangeNotifyResponse { RequestId = change.RequestId });

            case ClientConfigMetricRequest:
                // The server asks every connection it holds for a client IP for configuration
                // metrics and merges the answers. Only the configuration stream has data, so this
                // one answers with an empty result: leaving it unanswered makes the server wait for
                // a reply that never comes, time out, and fail the whole admin call.
                return Task.FromResult<NacosResponse?>(new ClientConfigMetricResponse());

            default:
                return Task.FromResult<NacosResponse?>(null);
        }
    }

    /// <summary>
    /// Applies a naming push without letting a failure escape an unobserved task.
    /// </summary>
    /// <param name="notification">The push, which carries the complete instance list.</param>
    /// <param name="ct">A token that cancels the work.</param>
    /// <returns>A task that completes once the push was applied or the failure was logged.</returns>
    private async Task ApplyServiceChangeAsync(
        NotifySubscriberRequest notification,
        CancellationToken ct)
    {
        try
        {
            await _naming.OnServiceChangedAsync(notification, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Shutdown; nothing to report.
        }
        catch (Exception ex)
        {
            // A timer-like path with no caller would otherwise surface this as an unobserved task
            // failure; the next push carries the complete list, so a failed one is recoverable.
            NacosNamingLog.ChangeProcessingFailed(
                _logger,
                notification.ServiceName ?? notification.ServiceInfo?.Name ?? "<unknown>",
                ex.Message);
        }
    }

    /// <summary>
    /// Fetches and delivers the content for a change notification.
    /// </summary>
    /// <param name="notification">The notification.</param>
    /// <param name="ct">A token that cancels the work.</param>
    /// <returns>A task that completes once listeners were notified.</returns>
    private async Task FetchChangedConfigAsync(
        ConfigChangeNotifyRequest notification,
        CancellationToken ct)
    {
        try
        {
            // Deliberately not awaited by the caller: the read loop must keep flowing while the
            // new content is fetched.
            await _config.OnConfigChangedAsync(notification, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Shutdown; nothing to report.
        }
        catch (Exception ex)
        {
            NacosConfigLog.ChangeProcessingFailed(
                _logger, notification.DataId ?? "<unknown>", ex.Message);
        }
    }

    /// <summary>
    /// Creates the HTTP client used for authentication.
    /// </summary>
    /// <param name="tls">The TLS settings.</param>
    /// <returns>A client with the configured TLS behaviour, or a default client.</returns>
    private static HttpClient CreateHttpClient(NacosTlsOptions tls)
    {
        SocketsHttpHandler? handler = NacosTlsHandler.CreateHandler(tls);
        return handler is null ? new HttpClient() : new HttpClient(handler);
    }

    /// <summary>
    /// Creates the configuration snapshot store when local caching is enabled.
    /// </summary>
    /// <param name="options">The client options.</param>
    /// <param name="loggerFactory">The factory the store logs through.</param>
    /// <returns>The store, or <see langword="null"/> when caching is disabled.</returns>
    private static NacosConfigSnapshotStore? CreateConfigSnapshotStore(
        NacosOptions options,
        ILoggerFactory loggerFactory) =>
        options.Config.EnableLocalCache
            ? new NacosConfigSnapshotStore(
                ResolveCacheDirectory(options), loggerFactory.CreateLogger<NacosConfigSnapshotStore>())
            : null;

    /// <summary>
    /// Creates the service snapshot store when local caching is enabled.
    /// </summary>
    /// <param name="options">The client options.</param>
    /// <param name="loggerFactory">The factory the store logs through.</param>
    /// <returns>The store, or <see langword="null"/> when caching is disabled.</returns>
    private static NacosServiceSnapshotStore? CreateServiceSnapshotStore(
        NacosOptions options,
        ILoggerFactory loggerFactory) =>
        options.Naming.EnableLocalCache
            ? new NacosServiceSnapshotStore(
                ResolveCacheDirectory(options), loggerFactory.CreateLogger<NacosServiceSnapshotStore>())
            : null;

    /// <summary>
    /// Creates the AI snapshot store when local caching is enabled.
    /// </summary>
    /// <param name="options">The client options.</param>
    /// <param name="loggerFactory">The factory the store logs through.</param>
    /// <returns>The store, or <see langword="null"/> when caching is disabled.</returns>
    private static NacosAISnapshotStore? CreateAISnapshotStore(
        NacosOptions options,
        ILoggerFactory loggerFactory) =>
        options.AI.EnableLocalCache
            ? new NacosAISnapshotStore(
                ResolveCacheDirectory(options), loggerFactory.CreateLogger<NacosAISnapshotStore>())
            : null;

    /// <summary>
    /// Resolves the directory that holds local failover files.
    /// </summary>
    /// <param name="options">The client options.</param>
    /// <returns>The directory.</returns>
    /// <remarks>
    /// The user profile is the only location that is reliably writable across platforms, and
    /// per-user rather than per-machine so one user's snapshots cannot leak values into another's
    /// application. The namespace is a path segment so two namespaces never overwrite each other.
    /// </remarks>
    private static string ResolveCacheDirectory(NacosOptions options)
    {
        string directory = options.LocalCacheDirectory ?? string.Empty;

        if (!string.IsNullOrWhiteSpace(directory))
        {
            return directory;
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Lolitacoding.Nacos",
            options.Namespace);
    }
}
