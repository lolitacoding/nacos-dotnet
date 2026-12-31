namespace Lolitacoding.Nacos.Auth;

/// <summary>
/// Serializes password and OIDC refreshes. Shutdown cancels the active HTTP request and every
/// queued waiter, then releases the semaphore once all callers have left their finally blocks.
/// </summary>
internal sealed class NacosTokenRefreshGate : IAsyncDisposable, IDisposable
{
    private readonly Lock _lifetime = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _shutdown = new();
    private readonly TaskCompletionSource _drained = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task? _disposal;
    private int _callers;

    public void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_shutdown.IsCancellationRequested, this);

    public async ValueTask<string?> RunAsync(Func<CancellationToken, Task<string?>> refresh, CancellationToken ct)
    {
        lock (_lifetime)
        {
            ThrowIfDisposed();
            _callers++;
        }

        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _shutdown.Token);
            await _gate.WaitAsync(linked.Token).ConfigureAwait(false);
            try
            {
                // CancelAsync marks shutdown before it notifies each linked waiter.
                _shutdown.Token.ThrowIfCancellationRequested();
                linked.Token.ThrowIfCancellationRequested();
                return await refresh(linked.Token).ConfigureAwait(false);
            }
            finally
            {
                _gate.Release();
            }
        }
        finally
        {
            lock (_lifetime)
            {
                if (--_callers == 0 && _shutdown.IsCancellationRequested)
                {
                    _drained.TrySetResult();
                }
            }
        }
    }

    public ValueTask DisposeAsync()
    {
        lock (_lifetime)
        {
            return new ValueTask(_disposal ??= DisposeCoreAsync());
        }
    }

    private async Task DisposeCoreAsync()
    {
        if (_callers == 0)
        {
            _drained.TrySetResult();
        }

        try
        {
            await _shutdown.CancelAsync().ConfigureAwait(false);
        }
        finally
        {
            await _drained.Task.ConfigureAwait(false);
            _gate.Dispose();
            _shutdown.Dispose();
        }
    }

    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();
}
