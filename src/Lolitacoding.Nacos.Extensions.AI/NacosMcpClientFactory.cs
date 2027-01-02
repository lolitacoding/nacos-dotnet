using Lolitacoding.Nacos.AI;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;

namespace Lolitacoding.Nacos.Extensions.AI;

/// <summary>Opens MCP sessions using server details resolved from Nacos.</summary>
/// <remarks>
/// Each connection resolves the requested server version and opens a separate session. Its tools
/// are executable <c>AIFunction</c> instances that can be added to <c>ChatOptions.Tools</c>.
/// Keep the returned session alive while using its tools, and dispose it after the last invocation.
/// Registry subscriptions and MCP session reconnection remain explicit application decisions.
/// </remarks>
public sealed class NacosMcpClientFactory
{
    private readonly INacosMcpRegistry _registry;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILoggerFactory? _loggerFactory;

    /// <summary>Initializes a factory that uses the specified registry and HTTP client factory.</summary>
    /// <param name="registry">The registry that resolves server versions and endpoints.</param>
    /// <param name="httpClientFactory">The factory for the named MCP HTTP client.</param>
    /// <param name="loggerFactory">An optional logger factory for MCP diagnostics.</param>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    public NacosMcpClientFactory(
        INacosMcpRegistry registry,
        IHttpClientFactory httpClientFactory,
        ILoggerFactory? loggerFactory = null)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(httpClientFactory);

        _registry = registry;
        _httpClientFactory = httpClientFactory;
        _loggerFactory = loggerFactory;
    }

    /// <summary>Resolves a server from Nacos and connects an MCP client to it.</summary>
    /// <param name="serverName">The registered MCP server name.</param>
    /// <param name="version">The version, or null to resolve the latest version.</param>
    /// <param name="clientOptions">Optional MCP client capabilities, identity and request settings.</param>
    /// <param name="ct">A token that cancels discovery and session initialization.</param>
    /// <returns>A connected session owned by the caller.</returns>
    /// <exception cref="ArgumentException"><paramref name="serverName"/> is null or whitespace.</exception>
    /// <exception cref="NotSupportedException">The server does not expose an HTTP MCP transport.</exception>
    /// <exception cref="InvalidOperationException">No usable client endpoint is available or its metadata is invalid.</exception>
    /// <remarks>
    /// Frontend endpoints take precedence over backend endpoints. A protocol bridge must advertise
    /// a frontend endpoint. SSE and streamable HTTP are supported; local commands and backend HTTP
    /// or Dubbo APIs require their own protocol adapters. Nacos credentials are not forwarded to MCP.
    /// A query string in the selected endpoint path replaces the address query. A path without
    /// a query preserves the address query; a trailing question mark explicitly clears it.
    /// </remarks>
    public async Task<NacosMcpSession> ConnectAsync(
        string serverName,
        string? version = null,
        McpClientOptions? clientOptions = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serverName);
        ct.ThrowIfCancellationRequested();

        NacosMcpServerDetail server = await _registry.GetServerAsync(serverName, version, ct).ConfigureAwait(false);
        HttpClientTransportOptions transportOptions = CreateTransportOptions(server);
        ct.ThrowIfCancellationRequested();

        HttpClient httpClient = _httpClientFactory.CreateClient(NacosAIServiceCollectionExtensions.McpHttpClientName);
        HttpClientTransport? transport = null;
        try
        {
            transport = new HttpClientTransport(transportOptions, httpClient, _loggerFactory, ownsHttpClient: true);
            McpClient client = await McpClient.CreateAsync(transport, clientOptions, _loggerFactory, ct).ConfigureAwait(false);
            return new NacosMcpSession(client, transport);
        }
        catch
        {
            if (transport is not null)
            {
                await transport.DisposeAsync().ConfigureAwait(false);
            }
            else
            {
                httpClient.Dispose();
            }

            throw;
        }
    }

    /// <summary>Projects the registry endpoint into the MCP SDK transport options.</summary>
    internal static HttpClientTransportOptions CreateTransportOptions(NacosMcpServerDetail server)
    {
        ArgumentNullException.ThrowIfNull(server);

        bool hasFrontend = server.FrontendEndpoints is { Count: > 0 };
        if (!hasFrontend && !string.IsNullOrWhiteSpace(server.FrontProtocol) &&
            !string.Equals(server.FrontProtocol, server.Protocol, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The MCP protocol bridge has no frontend endpoint.");
        }

        IList<NacosMcpEndpointInfo>? endpoints = hasFrontend ? server.FrontendEndpoints : server.BackendEndpoints;
        NacosMcpEndpointInfo? endpoint = endpoints?.FirstOrDefault();
        string? protocol = NonEmpty(server.FrontProtocol) ?? NonEmpty(server.Protocol) ?? endpoint?.Protocol;
        HttpTransportMode mode = protocol?.ToLowerInvariant() switch
        {
            NacosMcpProtocol.Streamable => HttpTransportMode.StreamableHttp,
            NacosMcpProtocol.Sse => HttpTransportMode.Sse,
            _ => throw new NotSupportedException($"The MCP transport '{protocol}' is not supported. Expose an mcp-streamable or mcp-sse endpoint."),
        };

        if (endpoint is null || string.IsNullOrWhiteSpace(endpoint.Address))
        {
            throw new InvalidOperationException("The MCP server has no resolved client endpoint.");
        }

        return new HttpClientTransportOptions
        {
            Name = server.Name,
            Endpoint = CreateEndpointUri(endpoint, server.RemoteServerConfig?.ExportPath, mode),
            TransportMode = mode,
            AdditionalHeaders = CreateHeaders(endpoint.Headers),
        };
    }

    private static Uri CreateEndpointUri(NacosMcpEndpointInfo endpoint, string? exportPath, HttpTransportMode mode)
    {
        if (endpoint.Port is < 0 or > 65535)
        {
            throw new InvalidOperationException("The MCP endpoint port is outside the TCP port range.");
        }

        string address = endpoint.Address!;
        UriBuilder builder;
        if (address.Contains("://", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(address, UriKind.Absolute, out Uri? uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                throw new InvalidOperationException("The MCP endpoint address must use HTTP or HTTPS.");
            }

            builder = new UriBuilder(uri);
        }
        else
        {
            string scheme = string.Equals(endpoint.Protocol, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                ? Uri.UriSchemeHttps
                : Uri.UriSchemeHttp;
            try
            {
                builder = new UriBuilder(scheme, address);
            }
            catch (UriFormatException ex)
            {
                throw new InvalidOperationException("The MCP endpoint address is invalid.", ex);
            }
        }

        if (!string.IsNullOrEmpty(builder.UserName) || !string.IsNullOrEmpty(builder.Password) ||
            !string.IsNullOrEmpty(builder.Fragment))
        {
            throw new InvalidOperationException("The MCP endpoint must not contain user information or a URI fragment.");
        }

        if (endpoint.Port > 0)
        {
            builder.Port = endpoint.Port;
        }

        string? path = NonEmpty(endpoint.Path) ?? NonEmpty(exportPath);
        if (path is not null)
        {
            int queryStart = path.IndexOf('?');
            if (queryStart < 0)
            {
                builder.Path = path;
            }
            else
            {
                builder.Path = path[..queryStart];
                builder.Query = queryStart == path.Length - 1 ? string.Empty : path[queryStart..];
            }
        }
        else if (builder.Path is "" or "/")
        {
            builder.Path = mode == HttpTransportMode.Sse ? "/sse" : "/mcp";
        }

        return builder.Uri;
    }

    private static Dictionary<string, string> CreateHeaders(IList<NacosMcpKeyValueInput>? headers)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (NacosMcpKeyValueInput header in headers ?? [])
        {
            if (string.IsNullOrWhiteSpace(header.Name))
            {
                throw new InvalidOperationException("An MCP endpoint header has no name.");
            }

            string? value = header.Value ?? header.DefaultValue;
            // A required descriptor may intentionally omit its secret. The named HTTP client
            // or an authentication handler can supply it when the request is sent.
            if (value is not null)
            {
                result[header.Name] = value;
            }
        }

        return result;
    }

    private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
