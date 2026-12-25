using Lolitacoding.Nacos.Client;
using Lolitacoding.Nacos.Config;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lolitacoding.Nacos.Extensions.Configuration;

/// <summary>
/// Serves Nacos configuration through the standard
/// <see cref="Microsoft.Extensions.Configuration.IConfigurationProvider"/> contract.
/// </summary>
/// <remarks>
/// <para>
/// The provider keeps one section per data id and re-merges them whenever a data id changes.
/// Rebuilding the whole view rather than patching the changed keys is what makes removals
/// correct: when an operator deletes a key from a document, its flattened key must disappear,
/// which a key-by-key update would leave behind.
/// </para>
/// <para>
/// Loading is synchronous because the configuration system is synchronous. The read happens on
/// the calling thread and completes before <see cref="Load"/> returns, so an application can
/// depend on the values being present the moment it reads them.
/// </para>
/// </remarks>
internal sealed class NacosConfigurationProvider : ConfigurationProvider, IDisposable
{
    private readonly NacosConfigurationSourceOptions _options;
    private readonly ILogger _logger;

    // Load and disposal own the client lifetime. Callbacks take only _sync, since Load waits
    // synchronously for each listener to supply its first value.
    private readonly Lock _lifetime = new();
    private readonly Lock _sync = new();
    private Watch? _active;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="NacosConfigurationProvider"/> class.
    /// </summary>
    /// <param name="options">The source options, already validated.</param>
    public NacosConfigurationProvider(NacosConfigurationSourceOptions options)
    {
        _options = options;
        _logger = (options.LoggerFactory ?? NullLoggerFactory.Instance)
            .CreateLogger("Lolitacoding.Nacos.Extensions.Configuration");
    }

    /// <inheritdoc />
    public override void Load()
    {
        Watch? previous;
        lock (_lifetime)
        {
            if (_disposed)
            {
                return;
            }

            var next = new Watch(NacosClient.Create(_options.ToClientOptions(), loggerFactory: _options.LoggerFactory));
            try
            {
                StartWatching(next);
                lock (_sync)
                {
                    // Publish only after all data ids have been seeded. A failed reload leaves
                    // the previous view and its live listeners available to the host.
                    Data = Merge(next);
                    previous = _active;
                    _active = next;
                }
            }
            catch
            {
                next.Dispose();
                throw;
            }
        }

        previous?.Dispose();
        OnReload();
        NacosConfigurationLog.Loaded(_logger, _options.DataIds.Count, Data.Count);
        NacosConfigurationLog.StartedWatching(
            _logger, _options.DataIds.Count, string.Join(", ", _options.DataIds));
    }

    /// <inheritdoc />
    void IDisposable.Dispose()
    {
        Watch? previous;
        lock (_lifetime)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            lock (_sync)
            {
                previous = _active;
                _active = null;
            }
        }

        previous?.Dispose();
        NacosConfigurationLog.StoppedWatching(_logger, _options.DataIds.Count);
    }

    private void StartWatching(Watch watch)
    {
        try
        {
            watch.Client.ConnectAsync().GetAwaiter().GetResult();
        }
        catch (NacosException ex) when (_options.Optional)
        {
            NacosConfigurationLog.ConnectFailed(_logger, ex.Message);
        }

        foreach (string dataId in _options.DataIds)
        {
            Subscribe(watch, dataId);
        }
    }

    private void Subscribe(Watch watch, string dataId)
    {
        var key = new NacosConfigKey(dataId, _options.GroupName, _options.Namespace);

        try
        {
            // Registering a listener also delivers the current value, so this both seeds the
            // section and arranges to be told about later changes.
            IAsyncDisposable subscription = watch.Client
                .Config
                .AddListenerAsync(key, (change, _) => OnChangeAsync(watch, dataId, change))
                .GetAwaiter()
                .GetResult();

            watch.Subscriptions.Add(subscription);
        }
        catch (NacosException ex) when (_options.Optional)
        {
            NacosConfigurationLog.SubscribeFailed(_logger, dataId, ex.Message);
        }
    }

    private Task OnChangeAsync(Watch watch, string dataId, NacosConfigChange change)
    {
        Dictionary<string, string?> section = change.Content is null
            // A deleted data id contributes nothing; its keys must vanish from the view.
            ? new Dictionary<string, string?>(StringComparer.Ordinal)
            : NacosConfigurationParser.Parse(
                dataId,
                change.Result.ContentType,
                change.Content,
                _logger);

        bool changed;
        lock (_sync)
        {
            changed = !SectionsEqual(watch.Sections.GetValueOrDefault(dataId), section);
            watch.Sections[dataId] = section;
            if (watch != _active)
            {
                // Initial values seed a pending load. Late callbacks belong to a retired client.
                return Task.CompletedTask;
            }

            if (changed)
            {
                Data = Merge(watch);
            }
        }

        if (changed)
        {
            NacosConfigurationLog.Reloading(_logger, dataId);
            OnReload();
        }
        else
        {
            NacosConfigurationLog.ContentUnchanged(_logger, dataId);
        }

        return Task.CompletedTask;
    }

    private Dictionary<string, string?> Merge(Watch watch)
    {
        var merged = new Dictionary<string, string?>(StringComparer.Ordinal);
        // Later data ids take precedence over earlier ones.
        foreach (string dataId in _options.DataIds)
        {
            if (watch.Sections.TryGetValue(dataId, out Dictionary<string, string?>? section))
            {
                foreach (KeyValuePair<string, string?> entry in section)
                {
                    merged[entry.Key] = entry.Value;
                }
            }
        }

        return merged;
    }

    private sealed class Watch(NacosClient client) : IDisposable
    {
        public NacosClient Client { get; } = client;
        public List<IAsyncDisposable> Subscriptions { get; } = [];
        public Dictionary<string, Dictionary<string, string?>> Sections { get; } = new(StringComparer.Ordinal);

        public void Dispose()
        {
            using IDisposable owner = Client;
            foreach (IAsyncDisposable subscription in Subscriptions)
            {
                try
                {
                    subscription.DisposeAsync().AsTask().GetAwaiter().GetResult();
                }
                catch (NacosException)
                {
                    // The client closes the connection even if the server cannot unsubscribe.
                }
            }
        }
    }

    /// <summary>
    /// Determines whether two sections carry the same keys and values.
    /// </summary>
    /// <param name="current">The section currently held, or <see langword="null"/>.</param>
    /// <param name="candidate">The section that arrived.</param>
    /// <returns><see langword="true"/> when they are equivalent.</returns>
    private static bool SectionsEqual(
        Dictionary<string, string?>? current,
        Dictionary<string, string?> candidate)
    {
        if (current is null || current.Count != candidate.Count)
        {
            return false;
        }

        foreach (KeyValuePair<string, string?> entry in candidate)
        {
            if (!current.TryGetValue(entry.Key, out string? value)
                || !string.Equals(value, entry.Value, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }
}
