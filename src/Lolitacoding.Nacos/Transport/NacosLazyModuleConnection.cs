using Lolitacoding.Nacos.Auth;
using Lolitacoding.Nacos.Internal;
using Lolitacoding.Nacos.Protocol.Messages;
using Microsoft.Extensions.Logging;

namespace Lolitacoding.Nacos.Transport;

/// <summary>
/// Shares one initial handshake between all callers. Once published, the transport owns
/// recovery and replay, even while it temporarily has no channel.
/// </summary>
internal sealed class NacosLazyModuleConnection : IAsyncDisposable
{
    private readonly Func<NacosGrpcConnection> _create;
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _shutdown = new();
    private Task<NacosGrpcConnection>? _attempt;
    private volatile NacosGrpcConnection? _connection;
    private Task? _restart;
    private Task? _disposal;
    private bool _closing;

    public NacosLazyModuleConnection(
        NacosOptions options,
        NacosConnectionModule module,
        IReadOnlyList<NacosServerAddress> servers,
        INacosChannelFactory channelFactory,
        TimeProvider timeProvider,
        ILogger logger,
        Random? random = null,
        INacosAuthProvider? authProvider = null,
        IReadOnlyDictionary<string, string>? extraLabels = null)
    {
        ServerList = servers as NacosServerList ?? new NacosServerList(servers);
        _create = () => new NacosGrpcConnection(
            options, module, ServerList, channelFactory, timeProvider, logger, random, authProvider, extraLabels);
    }

    // The module wires its handlers before first use. Each candidate receives them before setup.
    public event Func<NacosTransportState, CancellationToken, Task>? Reconnected;
    public event Func<NacosRequest, CancellationToken, Task<NacosResponse?>>? ServerRequestReceived;

    internal NacosServerList ServerList { get; }
    public NacosTransportState State => _connection?.State ?? NacosTransportState.Disconnected;
    public IReadOnlyDictionary<string, bool> ServerAbilities =>
        _connection?.ServerAbilities ?? System.Collections.Frozen.FrozenDictionary<string, bool>.Empty;

    public Task ConnectAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_closing, this);
            if (_restart is { IsCompleted: false })
            {
                return _restart.WaitAsync(ct);
            }

            if (_connection is { RecoveryExhausted: true } connection)
            {
                // Keep the published transport and its replay handlers. Only restart on a
                // deliberate preconnection, never in response to a status query or timer.
                _restart = connection.ConnectAsync(_shutdown.Token);
                return _restart.WaitAsync(ct);
            }

            return GetAsync(ct);
        }
    }

    public async Task<TResponse> RequestAsync<TResponse>(NacosRequest request, CancellationToken ct)
        where TResponse : NacosResponse
    {
        NacosGrpcConnection connection = _connection ?? await GetAsync(ct).ConfigureAwait(false);
        return await connection.RequestAsync<TResponse>(request, ct).ConfigureAwait(false);
    }

    public Task<NacosGrpcConnection> GetAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Task<NacosGrpcConnection> attempt;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_closing, this);
            if (_attempt is null || _attempt.IsFaulted || _attempt.IsCanceled)
            {
                _attempt = InitializeAsync(_shutdown.Token);
            }

            attempt = _attempt;
        }

        return attempt.WaitAsync(ct);
    }

    private async Task<NacosGrpcConnection> InitializeAsync(CancellationToken ct)
    {
        NacosGrpcConnection candidate = _create();
        try
        {
            candidate.Reconnected += Reconnected;
            candidate.ServerRequestReceived += ServerRequestReceived;
            await candidate.ConnectAsync(ct).ConfigureAwait(false);
            lock (_gate)
            {
                ct.ThrowIfCancellationRequested();
                ObjectDisposedException.ThrowIf(_closing, this);
                _connection = candidate;
            }

            return candidate;
        }
        catch
        {
            // Also detach from the shared address list when a failed candidate never escaped.
            await candidate.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Reject new handshakes while allowing an existing AI publication to be removed.</summary>
    internal void StopInitializing()
    {
        lock (_gate)
        {
            if (_connection is null && !_closing)
            {
                _closing = true;
                _disposal = DisposeCoreAsync();
            }
        }
    }

    public ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            _closing = true;
            return new ValueTask(_disposal ??= DisposeCoreAsync());
        }
    }

    private async Task DisposeCoreAsync()
    {
        await _shutdown.CancelAsync().ConfigureAwait(false);
        if (_restart is { } restart)
        {
            await restart.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        if (_attempt is { } attempt)
        {
            // The attempt owns a failed candidate. Its error goes to the waiters, while
            // shutdown only needs to wait for candidate cleanup to finish.
            await ((Task)attempt).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        if (_connection is { } connection)
        {
            _connection = null;
            await connection.DisposeAsync().ConfigureAwait(false);
        }

        Reconnected = null;
        ServerRequestReceived = null;
        _attempt = null;
        _shutdown.Dispose();
    }
}
