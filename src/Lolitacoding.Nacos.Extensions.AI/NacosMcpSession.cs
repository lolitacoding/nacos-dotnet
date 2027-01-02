using ModelContextProtocol.Client;

namespace Lolitacoding.Nacos.Extensions.AI;

/// <summary>Owns a discovered MCP client and the HTTP resources used by its session.</summary>
/// <remarks>
/// Keep the session alive while invoking its client or tools. Disposing the session closes the
/// MCP client before releasing the HTTP transport. The Nacos registry remains owned by its caller.
/// </remarks>
public sealed class NacosMcpSession : IAsyncDisposable
{
    private readonly HttpClientTransport _transport;
    private readonly Lock _disposeLock = new();
    private Task? _disposeTask;

    /// <summary>Initializes a session that owns both MCP SDK resources.</summary>
    internal NacosMcpSession(McpClient client, HttpClientTransport transport)
    {
        Client = client;
        _transport = transport;
    }

    /// <summary>Gets the connected SDK client used to discover and invoke tools and other MCP capabilities.</summary>
    /// <remarks>Dispose the owning session after the last operation, including any tool invocation.</remarks>
    public McpClient Client { get; }

    /// <summary>Closes the MCP client and releases its HTTP resources.</summary>
    /// <returns>An operation shared by repeated and concurrent disposal calls.</returns>
    public ValueTask DisposeAsync()
    {
        lock (_disposeLock)
        {
            return new ValueTask(_disposeTask ??= DisposeCoreAsync());
        }
    }

    private async Task DisposeCoreAsync()
    {
        try
        {
            await Client.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            await _transport.DisposeAsync().ConfigureAwait(false);
        }
    }
}
