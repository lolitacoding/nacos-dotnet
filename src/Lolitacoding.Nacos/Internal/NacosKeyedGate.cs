namespace Lolitacoding.Nacos.Internal;

/// <summary>
/// Serialises asynchronous work per key while keeping a gate only for keys that have callers.
/// </summary>
/// <remarks>
/// A plain lookup followed by a semaphore wait is not enough when the entry can be removed: a
/// caller can take the entry another caller is about to drop and then wait on a semaphore no one
/// will release. Taking the reference and creating the semaphore under the same lock closes that
/// window, and removing the entry with the last reference keeps keys used once from accumulating
/// for the lifetime of the client.
/// </remarks>
internal sealed class NacosKeyedGate
{
    private readonly Lock _sync = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    /// <summary>
    /// Acquires the gate for a key.
    /// </summary>
    /// <param name="key">The key to serialise on.</param>
    /// <param name="ct">A token that cancels the wait.</param>
    /// <returns>A lease that releases the gate when it is disposed.</returns>
    public async ValueTask<Lease> AcquireAsync(string key, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(key);

        Entry entry;
        lock (_sync)
        {
            if (!_entries.TryGetValue(key, out entry!))
            {
                entry = new Entry();
                _entries.Add(key, entry);
            }

            entry.References++;
        }

        try
        {
            await entry.Semaphore.WaitAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            // The semaphore was never taken, so only the reference is given back.
            ReleaseReference(key, entry);
            throw;
        }

        return new Lease(this, key, entry);
    }

    private void Release(string key, Entry entry)
    {
        // The semaphore is released before the reference is dropped: the last reference may then
        // remove the entry, and a caller arriving in between must find a semaphore that is free.
        entry.Semaphore.Release();
        ReleaseReference(key, entry);
    }

    private void ReleaseReference(string key, Entry entry)
    {
        lock (_sync)
        {
            if (--entry.References == 0)
            {
                _entries.Remove(key);
            }
        }
    }

    /// <summary>
    /// Holds one key's gate until it is disposed.
    /// </summary>
    internal sealed class Lease : IDisposable
    {
        private readonly NacosKeyedGate _owner;
        private readonly string _key;
        private readonly Entry _entry;

        internal Lease(NacosKeyedGate owner, string key, Entry entry)
        {
            _owner = owner;
            _key = key;
            _entry = entry;
        }

        /// <inheritdoc />
        public void Dispose() => _owner.Release(_key, _entry);
    }

    /// <summary>
    /// The semaphore and reference count of one key.
    /// </summary>
    internal sealed class Entry
    {
        public SemaphoreSlim Semaphore { get; } = new(1, 1);

        public int References { get; set; }
    }
}
