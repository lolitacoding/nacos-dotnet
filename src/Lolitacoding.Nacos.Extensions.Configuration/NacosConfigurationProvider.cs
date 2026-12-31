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
        Watch next;
        Watch? previous;
        lock (_lifetime)
        {
            if (_disposed)
            {
                return;
            }

            _options.ValidateSource();
            next = new Watch(_options);
            try
            {
                // Optional permits a partial first load. Replacing a working view with a
                // partially subscribed candidate would lose both data and future updates.
                bool allowPartialLoad = _active is null && _options.Client.Optional;
                StartWatching(next, allowPartialLoad);
                lock (_sync)
                {
                    // The listener API isolates callback failures. A subscription handle alone
                    // cannot prove its initial callback finished parsing the section.
                    if (!allowPartialLoad && next.Keys.Any(key => !next.Sections.ContainsKey(key.DataId)))
                    {
                        throw new NacosConfigurationException(
                            "A Nacos configuration listener failed to supply its initial value.");
                    }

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

        // IConfigurationRoot.Reload raises its own change notification after all providers load.
        NacosConfigurationLog.Loaded(_logger, next.Keys.Length, Data.Count);
        NacosConfigurationLog.StartedWatching(
            _logger, next.Keys.Length, string.Join(", ", next.Keys.Select(key => key.DataId)));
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
        NacosConfigurationLog.StoppedWatching(_logger, previous?.Keys.Length ?? 0);
    }

    private void StartWatching(Watch watch, bool allowPartialLoad)
    {
        try
        {
            watch.Client.ConnectModulesAsync(NacosModules.Config).GetAwaiter().GetResult();
        }
        catch (NacosException ex) when (allowPartialLoad)
        {
            NacosConfigurationLog.ConnectFailed(_logger, ex.Message);
        }

        foreach (NacosConfigKey key in watch.Keys)
        {
            try
            {
                // Registering a listener also delivers the current value for the section.
                IAsyncDisposable subscription = watch.Client.Config
                    .AddListenerAsync(key, (change, _) => OnChangeAsync(watch, key.DataId, change))
                    .GetAwaiter()
                    .GetResult();

                watch.Subscriptions.Add(subscription);
            }
            catch (NacosException ex) when (allowPartialLoad)
            {
                NacosConfigurationLog.SubscribeFailed(_logger, key.DataId, ex.Message);
            }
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

    private static Dictionary<string, string?> Merge(Watch watch)
    {
        var merged = new Dictionary<string, string?>(StringComparer.Ordinal);
        // Later data ids take precedence over earlier ones.
        foreach (NacosConfigKey key in watch.Keys)
        {
            if (watch.Sections.TryGetValue(key.DataId, out Dictionary<string, string?>? section))
            {
                foreach (KeyValuePair<string, string?> entry in section)
                {
                    merged[entry.Key] = entry.Value;
                }
            }
        }

        return merged;
    }

    private sealed class Watch(NacosConfigurationSourceOptions options) : IDisposable
    {
        // The active merge order must survive changes to the options for a replacement load.
        public NacosConfigKey[] Keys { get; } =
            [.. options.DataIds.Select(id => new NacosConfigKey(id, options.GroupName))];
        public NacosClient Client { get; } = NacosClient.Create(options.Client, loggerFactory: options.LoggerFactory);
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
