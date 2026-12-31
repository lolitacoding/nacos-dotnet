using Lolitacoding.Nacos.Transport;
using Microsoft.Extensions.Logging;

namespace Lolitacoding.Nacos.Internal;

/// <summary>Joins work launched from timer, stream and address-list callbacks during shutdown.</summary>
internal sealed class NacosBackgroundTasks(ILogger logger)
{
    private readonly Lock _gate = new();
    private int _active;
    private TaskCompletionSource? _drained;

    public void Run(Func<Task> work)
    {
        lock (_gate)
        {
            if (_drained is not null)
            {
                return;
            }

            _active++;
        }

        _ = RunAsync(work);
    }

    private async Task RunAsync(Func<Task> work)
    {
        try
        {
            await work().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The owner canceled its loop.
        }
        catch (Exception ex)
        {
            NacosTransportLog.BackgroundTaskFailed(logger, ex.Message);
        }
        finally
        {
            lock (_gate)
            {
                if (--_active == 0)
                {
                    _drained?.TrySetResult();
                }
            }
        }
    }

    public Task StopAsync()
    {
        lock (_gate)
        {
            _drained ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            if (_active == 0)
            {
                _drained.TrySetResult();
            }

            return _drained.Task;
        }
    }
}
