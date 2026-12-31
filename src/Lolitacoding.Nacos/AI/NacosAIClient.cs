using Lolitacoding.Nacos.Auth;
using Lolitacoding.Nacos.Internal;
using Lolitacoding.Nacos.Protocol.Messages;
using Lolitacoding.Nacos.Transport;
using Microsoft.Extensions.Logging;

namespace Lolitacoding.Nacos.AI;

/// <summary>
/// Owns the AI registry connection and the per-resource clients that use it.
/// </summary>
/// <remarks>
/// <para>
/// Every AI resource is served by the same server-side module, and Nacos routes a connection to
/// that module by the <c>module</c> label it declares during the handshake, so the whole registry
/// shares one connection rather than opening one per resource type.
/// </para>
/// <para>
/// The connection is created the first time a resource is used, which is why this type exists
/// separately from the clients it hands out: the clients are cheap and can be created up front,
/// while the connection cannot.
/// </para>
/// </remarks>
internal sealed class NacosAIClient : INacosAIClient, IDisposable
{
    private readonly NacosLazyModuleConnection _connection;
    private readonly NacosAIHttpPublicationCoordinator _coordinator;
    private readonly NacosMcpClient _mcp;
    private readonly NacosPromptClient _prompt;
    private readonly NacosSkillClient _skill;
    private readonly NacosAgentSpecClient _agentSpec;
    private readonly NacosAgentCardClient _agentCard;
    private readonly NacosAgentRegistryClient _agent;

    /// <summary>
    /// This process's AI publisher identity.
    /// </summary>
    /// <remarks>
    /// Nacos records the identifier with every MCP or agent endpoint a connection registers, so an
    /// endpoint can be attributed to the process that owns it — which is what lets a stale endpoint
    /// be cleaned up after a restart. It is minted once per client rather than per connection so a
    /// reconnect does not orphan what the previous connection registered.
    /// </remarks>
    private readonly string _clientUuid = Guid.NewGuid().ToString();

    private readonly Lazy<Task> _disposal;
    private volatile bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="NacosAIClient"/> class.
    /// </summary>
    /// <param name="options">The client options.</param>
    /// <param name="servers">The parsed server addresses.</param>
    /// <param name="channelFactory">The channel factory that opens the gRPC channels.</param>
    /// <param name="httpClient">The client the AI module's HTTP-only resources are read over.</param>
    /// <param name="timeProvider">The clock used for reconnect timing.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="random">The random source used for reconnect jitter.</param>
    /// <param name="authProvider">Supplies the access token, or <see langword="null"/> for none.</param>
    /// <param name="snapshots">
    /// The disk failover store, or <see langword="null"/> when resources are kept in memory only.
    /// </param>
    public NacosAIClient(
        NacosOptions options,
        IReadOnlyList<NacosServerAddress> servers,
        INacosChannelFactory channelFactory,
        HttpClient httpClient,
        TimeProvider timeProvider,
        ILoggerFactory loggerFactory,
        Random? random = null,
        INacosAuthProvider? authProvider = null,
        NacosAISnapshotStore? snapshots = null)
    {
        _disposal = new Lazy<Task>(DisposeCoreAsync);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(servers);
        ArgumentNullException.ThrowIfNull(channelFactory);
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(loggerFactory);

        ILogger<NacosGrpcConnection> connectionLogger = loggerFactory.CreateLogger<NacosGrpcConnection>();

        var labels = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [NacosAIRemote.ClientUuidLabel] = _clientUuid,
        };

        _connection = new NacosLazyModuleConnection(
            options,
            NacosConnectionModule.AI,
            servers,
            channelFactory,
            timeProvider,
            connectionLogger,
            random,
            authProvider,
            labels);
        _connection.Reconnected += OnReconnectedAsync;
        _connection.ServerRequestReceived += OnServerRequestAsync;

        var http = new NacosAIHttpClient(
            servers,
            httpClient,
            options.RequestTimeout,
            loggerFactory.CreateLogger<NacosAIHttpClient>(),
            authProvider,
            _clientUuid,
            timeProvider,
            options.ConnectionTimeout);

        // The MCP and agent registries publish endpoints over the same HTTP client identity, so one
        // coordinator heartbeats and replays both: the server keeps one liveness record per client,
        // and a client it has forgotten has to be reported to every module before any of them
        // replays.
        _coordinator = new NacosAIHttpPublicationCoordinator(
            timeProvider,
            loggerFactory.CreateLogger<NacosAIHttpPublicationCoordinator>());

        _mcp = new NacosMcpClient(
            this,
            options,
            timeProvider,
            loggerFactory.CreateLogger<NacosMcpClient>(),
            http,
            _coordinator,
            snapshots);
        _prompt = new NacosPromptClient(
            this,
            options,
            timeProvider,
            loggerFactory.CreateLogger<NacosPromptClient>(),
            http,
            snapshots);

        _skill = new NacosSkillClient(
            http, options, timeProvider, loggerFactory.CreateLogger<NacosSkillClient>(), snapshots);
        _agentSpec = new NacosAgentSpecClient(
            http, options, timeProvider, loggerFactory.CreateLogger<NacosAgentSpecClient>(), snapshots);

        _agentCard = new NacosAgentCardClient(
            this, options, timeProvider, loggerFactory.CreateLogger<NacosAgentCardClient>(), snapshots);

        _agent = new NacosAgentRegistryClient(
            this,
            options,
            timeProvider,
            loggerFactory,
            http,
            _coordinator,
            random,
            new NacosAgentHttpWatchClient(http, _clientUuid));
    }

    /// <inheritdoc />
    public INacosMcpRegistry Mcp => _mcp;

    /// <inheritdoc />
    public INacosPromptRegistry Prompt => _prompt;

    /// <inheritdoc />
    public INacosSkillRegistry Skill => _skill;

    /// <inheritdoc />
    public INacosAgentSpecRegistry AgentSpec => _agentSpec;

    /// <inheritdoc />
    public INacosAgentCardRegistry AgentCard => _agentCard;

    /// <inheritdoc />
    public INacosAgentRegistry Agent => _agent;

    internal Task ConnectAsync(CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _connection.ConnectAsync(ct);
    }

    /// <summary>
    /// Gets the AI registry connection, creating it if this is the first use.
    /// </summary>
    /// <param name="ct">A token that cancels the creation.</param>
    /// <returns>The connected connection.</returns>
    /// <exception cref="ObjectDisposedException">The client was disposed.</exception>
    public Task<NacosGrpcConnection> GetConnectionAsync(CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        return _connection.GetAsync(ct);
    }

    /// <summary>
    /// Gets the connection for an endpoint publication, including the removal a shutdown sends.
    /// </summary>
    /// <param name="ct">A token that cancels the creation.</param>
    /// <returns>The connection.</returns>
    /// <remarks>
    /// <see cref="DisposeAsync"/> stops new work before it disposes the modules, because each module
    /// removes what it published while the connection is still open. A removal is not new work, so it
    /// must not be refused by the disposed guard the public methods use. The publication managers
    /// reject a registration after they are closed themselves, so reaching the connection here
    /// cannot resurrect a publication the caller did not ask for.
    /// </remarks>
    internal Task<NacosGrpcConnection> GetConnectionForPublicationAsync(CancellationToken ct) =>
        _connection.GetAsync(ct);

    /// <summary>
    /// Replays every endpoint this process published.
    /// </summary>
    /// <param name="state">The state the transport reached.</param>
    /// <param name="ct">A token that cancels the work.</param>
    /// <returns>A task that completes once state was restored.</returns>
    private async Task OnReconnectedAsync(NacosTransportState state, CancellationToken ct)
    {
        if (_disposed)
        {
            return;
        }

        // The connection the watches were installed on is gone, so the server forgot them: they are
        // re-installed and re-read before the endpoints are replayed, because a caller following an
        // agent is waiting on a state that the outage may have changed. Only the gRPC endpoint
        // publications are replayed: an HTTP one is kept alive by its heartbeat and a reconnect says
        // nothing about it.
        await _agent.Watch.RestoreAsync(ct).ConfigureAwait(false);
        await _agent.RestoreEndpointsAsync(ct).ConfigureAwait(false);
        await _mcp.RestoreAsync(ct).ConfigureAwait(false);
        await _agentCard.RestoreAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Answers a message the server pushed to this connection.
    /// </summary>
    /// <param name="request">The pushed message.</param>
    /// <param name="ct">A token that cancels the work.</param>
    /// <returns>
    /// The reply, or <see langword="null"/> when no handler recognises the message.
    /// </returns>
    private Task<NacosResponse?> OnServerRequestAsync(NacosRequest request, CancellationToken ct) =>
        request is ClientConfigMetricRequest
            // The server asks every connection it holds for a client IP for configuration metrics
            // and merges the answers. This module has none to report, so it answers with an empty
            // result: staying silent makes the server wait for a reply that never comes, time out,
            // and fail the whole admin call.
            ? Task.FromResult<NacosResponse?>(new ClientConfigMetricResponse())
            : _agent.Watch.OnServerRequestAsync(request, ct);

    /// <inheritdoc />
    public ValueTask DisposeAsync() => new(_disposal.Value);

    private async Task DisposeCoreAsync()
    {
        _disposed = true;
        _connection.StopInitializing();

        // Stop replay before removing publications. The existing connection is still needed
        // to remove gRPC endpoints and watches, even when the other resources use HTTP.
        try
        {
            await _coordinator.DisposeAsync().ConfigureAwait(false);
            await Task.WhenAll(
                _agent.DisposeAsync().AsTask(),
                _agentCard.DisposeAsync().AsTask(),
                _agentSpec.DisposeAsync().AsTask(),
                _skill.DisposeAsync().AsTask(),
                _prompt.DisposeAsync().AsTask(),
                _mcp.DisposeAsync().AsTask()).ConfigureAwait(false);
        }
        finally
        {
            await _connection.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Releases the client synchronously.
    /// </summary>
    /// <remarks>
    /// Synchronous disposal also waits for endpoint removal. Prefer asynchronous disposal in hosts.
    /// </remarks>
    void IDisposable.Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();
}
