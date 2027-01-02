using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Lolitacoding.Nacos.AI;
using Lolitacoding.Nacos.Extensions.AI;
using Microsoft.Extensions.AI;
using ModelContextProtocol.Client;
using NSubstitute;

namespace Lolitacoding.Nacos.Tests.ExtensionsAI;

public sealed class NacosMcpClientFactoryTests
{
    [Theory]
    [InlineData(NacosMcpProtocol.Streamable, "/mcp", HttpTransportMode.StreamableHttp)]
    [InlineData(NacosMcpProtocol.Sse, "/sse", HttpTransportMode.Sse)]
    public void CreateTransportOptions_UsesTheDeclaredMcpTransport(
        string protocol, string path, HttpTransportMode mode)
    {
        NacosMcpServerDetail server = Server(protocol);

        HttpClientTransportOptions options = NacosMcpClientFactory.CreateTransportOptions(server);

        options.Endpoint.ShouldBe(new Uri("http://127.0.0.1:8080" + path));
        options.TransportMode.ShouldBe(mode);
    }

    [Fact]
    public void CreateTransportOptions_UsesFrontendAddressAndProtocolForABridgedServer()
    {
        NacosMcpServerDetail server = Server(NacosMcpProtocol.Stdio);
        server.FrontProtocol = NacosMcpProtocol.Streamable;
        server.FrontendEndpoints =
        [
            new() { Address = "https://gateway.example/mcp/weather", Port = 443 },
        ];

        HttpClientTransportOptions options = NacosMcpClientFactory.CreateTransportOptions(server);

        options.Endpoint.ShouldBe(new Uri("https://gateway.example/mcp/weather"));
        options.TransportMode.ShouldBe(HttpTransportMode.StreamableHttp);
    }

    [Fact]
    public void CreateTransportOptions_DoesNotCallABackendThatRequiresAProtocolBridge()
    {
        NacosMcpServerDetail server = Server(NacosMcpProtocol.Http);
        server.FrontProtocol = NacosMcpProtocol.Streamable;

        Should.Throw<InvalidOperationException>(() => NacosMcpClientFactory.CreateTransportOptions(server));
    }

    [Theory]
    [InlineData(NacosMcpProtocol.Stdio)]
    [InlineData(NacosMcpProtocol.Http)]
    [InlineData(NacosMcpProtocol.Dubbo)]
    public void CreateTransportOptions_RejectsProtocolsThatAreNotRemoteMcp(string protocol)
    {
        Should.Throw<NotSupportedException>(() =>
            NacosMcpClientFactory.CreateTransportOptions(Server(protocol)));
    }

    [Theory]
    [InlineData("https://tools.example/base?tenant=one", 0, null, null, null, "https://tools.example/base?tenant=one")]
    [InlineData("https://tools.example/base", 9443, "/custom", "/export", null, "https://tools.example:9443/custom")]
    [InlineData("https://tools.example/base", 0, null, "/export", null, "https://tools.example/export")]
    [InlineData("tools.example", 8443, "mcp", null, "https", "https://tools.example:8443/mcp")]
    [InlineData("::1", 8080, "/mcp", null, null, "http://[::1]:8080/mcp")]
    public void CreateTransportOptions_PreservesTheEndpointUriAndAppliesExplicitOverrides(
        string address, int port, string? path, string? exportPath, string? endpointProtocol, string expected)
    {
        NacosMcpServerDetail server = Server();
        server.BackendEndpoints =
        [
            new() { Address = address, Port = port, Path = path, Protocol = endpointProtocol },
        ];
        server.RemoteServerConfig = new NacosMcpRemoteServiceConfig { ExportPath = exportPath };

        NacosMcpClientFactory.CreateTransportOptions(server).Endpoint.ShouldBe(new Uri(expected));
    }

    [Theory]
    [InlineData(NacosMcpProtocol.Streamable, false, false)]
    [InlineData(NacosMcpProtocol.Streamable, true, false)]
    [InlineData(NacosMcpProtocol.Streamable, false, true)]
    [InlineData(NacosMcpProtocol.Sse, false, false)]
    [InlineData(NacosMcpProtocol.Sse, true, false)]
    [InlineData(NacosMcpProtocol.Sse, false, true)]
    public void CreateTransportOptions_PreservesEncodedPathAndQueryFromDiscoveredEndpoints(
        string protocol, bool useFrontend, bool useExportPath)
    {
        const string path = "/mcp%2Fv1?filter=a%26b%3Fc&tenant=one";
        NacosMcpServerDetail server = Server(protocol);
        var endpoint = new NacosMcpEndpointInfo
        {
            Address = "https://tools.example/base?tenant=old",
            Path = useExportPath ? null : path,
        };
        server.RemoteServerConfig = new NacosMcpRemoteServiceConfig
        {
            ExportPath = useExportPath ? path : "/ignored?tenant=export",
        };
        if (useFrontend)
        {
            server.Protocol = NacosMcpProtocol.Stdio;
            server.FrontProtocol = protocol;
            server.FrontendEndpoints = [endpoint];
        }
        else
        {
            server.BackendEndpoints = [endpoint];
        }

        Uri uri = NacosMcpClientFactory.CreateTransportOptions(server).Endpoint;

        uri.AbsoluteUri.ShouldBe("https://tools.example/mcp%2Fv1?filter=a%26b%3Fc&tenant=one");
        uri.Query.ShouldBe("?filter=a%26b%3Fc&tenant=one");
    }

    [Theory]
    [InlineData("/custom", null, "https://tools.example/custom?tenant=old")]
    [InlineData(null, "/export", "https://tools.example/export?tenant=old")]
    [InlineData("/custom?", null, "https://tools.example/custom")]
    [InlineData(null, "/export?", "https://tools.example/export")]
    [InlineData("/custom?tenant=endpoint", "/export?tenant=export", "https://tools.example/custom?tenant=endpoint")]
    [InlineData("/custom??tenant=one", null, "https://tools.example/custom??tenant=one")]
    public void CreateTransportOptions_AppliesTheSelectedPathsQueryOverride(
        string? path, string? exportPath, string expected)
    {
        NacosMcpServerDetail server = Server();
        server.BackendEndpoints =
        [
            new() { Address = "https://tools.example/base?tenant=old", Path = path },
        ];
        server.RemoteServerConfig = new NacosMcpRemoteServiceConfig { ExportPath = exportPath };

        Uri uri = NacosMcpClientFactory.CreateTransportOptions(server).Endpoint;

        uri.AbsoluteUri.ShouldBe(expected);
    }

    [Fact]
    public void CreateTransportOptions_UsesEndpointProtocolWhenTheServerDoesNotNameOne()
    {
        NacosMcpServerDetail server = Server();
        server.Protocol = null;
        server.BackendEndpoints![0].Protocol = NacosMcpProtocol.Sse;

        NacosMcpClientFactory.CreateTransportOptions(server).TransportMode.ShouldBe(HttpTransportMode.Sse);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(65536)]
    public void CreateTransportOptions_RejectsInvalidPorts(int port)
    {
        NacosMcpServerDetail server = Server();
        server.BackendEndpoints![0].Port = port;

        Should.Throw<InvalidOperationException>(() => NacosMcpClientFactory.CreateTransportOptions(server));
    }

    [Fact]
    public void CreateTransportOptions_PreservesExplicitHeaderValuesAndUsesDefaults()
    {
        NacosMcpServerDetail server = Server();
        server.BackendEndpoints![0].Headers =
        [
            new() { Name = "Authorization", Value = "Bearer provided", DefaultValue = "Bearer default", IsRequired = true },
            new() { Name = "X-Tenant", DefaultValue = "tenant-a", IsRequired = true },
            new() { Name = "X-Empty", Value = "", DefaultValue = "fallback" },
            new() { Name = "X-Optional" },
        ];

        IDictionary<string, string> headers = NacosMcpClientFactory.CreateTransportOptions(server).AdditionalHeaders!;

        headers["authorization"].ShouldBe("Bearer provided");
        headers["X-Tenant"].ShouldBe("tenant-a");
        headers["X-Empty"].ShouldBeEmpty();
        headers.ContainsKey("X-Optional").ShouldBeFalse();
    }

    [Fact]
    public void CreateTransportOptions_LeavesUnsetRequiredHeadersForTheApplicationToSupply()
    {
        NacosMcpServerDetail server = Server();
        server.BackendEndpoints![0].Headers = [new() { Name = "Authorization", IsRequired = true }];

        NacosMcpClientFactory.CreateTransportOptions(server).AdditionalHeaders!
            .ContainsKey("Authorization").ShouldBeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConnectAsync_AllowsTheApplicationToSupplyRequiredAuthorization(bool useHandler)
    {
        var registry = Substitute.For<INacosMcpRegistry, IAsyncDisposable>();
        NacosMcpServerDetail server = Server();
        server.BackendEndpoints![0].Headers = [new() { Name = "Authorization", IsRequired = true }];
        registry.GetServerAsync("weather", null, Arg.Any<CancellationToken>()).Returns(server);
        using var handler = new McpHttpHandler { ExpectedAuthorization = "Bearer application-token" };
        using HttpClient http = useHandler
            ? new HttpClient(new AuthenticationHandler(handler))
            : new HttpClient(handler);
        if (!useHandler)
        {
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "application-token");
        }

        var httpFactory = Substitute.For<IHttpClientFactory>();
        httpFactory.CreateClient(NacosAIServiceCollectionExtensions.McpHttpClientName).Returns(http);
        var factory = new NacosMcpClientFactory(registry, httpFactory);
        CancellationToken ct = TestContext.Current.CancellationToken;

        await using (NacosMcpSession session = await factory.ConnectAsync("weather", ct: ct))
        {
            McpClient client = session.Client;
            (await client.ListToolsAsync(cancellationToken: ct)).ShouldHaveSingleItem().Name.ShouldBe("echo");
        }

        handler.AuthorizationHeaders.ShouldNotBeEmpty();
        handler.AuthorizationHeaders.ShouldAllBe(value => value == "Bearer application-token");
        handler.IsDisposed.ShouldBeTrue();
        await ((IAsyncDisposable)registry).DidNotReceive().DisposeAsync();
    }

    [Fact]
    public async Task ConnectAsync_ReadsTheRequestedVersionAndExposesExecutableAIFunctions()
    {
        var registry = Substitute.For<INacosMcpRegistry>();
        registry.GetServerAsync("weather", "1.2", Arg.Any<CancellationToken>()).Returns(Server());
        using var handler = new McpHttpHandler();
        using var http = new HttpClient(handler);
        var httpFactory = Substitute.For<IHttpClientFactory>();
        httpFactory.CreateClient(NacosAIServiceCollectionExtensions.McpHttpClientName).Returns(http);
        var factory = new NacosMcpClientFactory(registry, httpFactory);
        CancellationToken ct = TestContext.Current.CancellationToken;

        await using NacosMcpSession session = await factory.ConnectAsync("weather", "1.2", ct: ct);
        McpClient client = session.Client;
        IList<McpClientTool> tools = await client.ListToolsAsync(cancellationToken: ct);
        AIFunction tool = tools.ShouldHaveSingleItem();
        object? result = await tool.InvokeAsync(new AIFunctionArguments { ["message"] = "hello" }, ct);

        tool.Name.ShouldBe("echo");
        tool.JsonSchema.GetProperty("properties").GetProperty("message").GetProperty("type").GetString().ShouldBe("string");
        result.ShouldBeOfType<TextContent>()!.Text.ShouldBe("Echo: hello");
        JsonElement call = handler.ToolCalls.ShouldHaveSingleItem();
        call.GetProperty("params").GetProperty("name").GetString().ShouldBe("echo");
        call.GetProperty("params").GetProperty("arguments").GetProperty("message").GetString().ShouldBe("hello");
        await registry.Received(1).GetServerAsync("weather", "1.2", ct);
    }

    [Fact]
    public async Task ConnectAsync_ToolsParticipateInTheMicrosoftFunctionInvocationPipeline()
    {
        var registry = Substitute.For<INacosMcpRegistry>();
        registry.GetServerAsync("weather", null, Arg.Any<CancellationToken>()).Returns(Server());
        using var handler = new McpHttpHandler();
        using var http = new HttpClient(handler);
        var httpFactory = Substitute.For<IHttpClientFactory>();
        httpFactory.CreateClient(Arg.Any<string>()).Returns(http);
        var factory = new NacosMcpClientFactory(registry, httpFactory);
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using NacosMcpSession session = await factory.ConnectAsync("weather", ct: ct);
        McpClient client = session.Client;
        IList<McpClientTool> tools = await client.ListToolsAsync(cancellationToken: ct);
        using var model = new ToolCallingChatClient();
        using IChatClient chat = new ChatClientBuilder(model).UseFunctionInvocation().Build();

        ChatResponse response = await chat.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Echo hello")],
            new ChatOptions { Tools = [.. tools] }, ct);

        response.Text.ShouldBe("Echo completed");
        model.RequestCount.ShouldBe(2);
        model.FunctionResult.ShouldNotBeNull();
        handler.ToolCalls.Count.ShouldBe(1);
    }

    [Fact]
    public async Task SessionDisposeAsync_ConcurrentAndRepeatedCallsCompleteTheSameCleanup()
    {
        var registry = Substitute.For<INacosMcpRegistry, IAsyncDisposable>();
        registry.GetServerAsync("weather", null, Arg.Any<CancellationToken>()).Returns(Server());
        using var handler = new McpHttpHandler();
        using var http = new HttpClient(handler);
        var httpFactory = Substitute.For<IHttpClientFactory>();
        httpFactory.CreateClient(Arg.Any<string>()).Returns(http);
        var factory = new NacosMcpClientFactory(registry, httpFactory);
        await using NacosMcpSession session = await factory.ConnectAsync(
            "weather", ct: TestContext.Current.CancellationToken);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task[] disposals = Enumerable.Range(0, 8).Select(async _ =>
        {
            await start.Task;
            await session.DisposeAsync();
        }).ToArray();

        start.SetResult();
        await Task.WhenAll(disposals);
        await session.DisposeAsync();

        handler.IsDisposed.ShouldBeTrue();
        handler.DisposeCount.ShouldBe(1);
        await ((IAsyncDisposable)registry).DidNotReceive().DisposeAsync();
    }

    [Fact]
    public async Task ConnectAsync_CancellationBeforeDiscoveryDoesNotCreateAnHttpClient()
    {
        var registry = Substitute.For<INacosMcpRegistry>();
        var httpFactory = Substitute.For<IHttpClientFactory>();
        var factory = new NacosMcpClientFactory(registry, httpFactory);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() =>
            factory.ConnectAsync("weather", ct: cancellation.Token));

        registry.ReceivedCalls().ShouldBeEmpty();
        httpFactory.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task ConnectAsync_FailedInitializationDisposesTheHttpClient()
    {
        var registry = Substitute.For<INacosMcpRegistry>();
        registry.GetServerAsync("weather", null, Arg.Any<CancellationToken>()).Returns(Server());
        using var handler = new McpHttpHandler { FailInitialization = true };
        using var http = new HttpClient(handler);
        var httpFactory = Substitute.For<IHttpClientFactory>();
        httpFactory.CreateClient(Arg.Any<string>()).Returns(http);
        var factory = new NacosMcpClientFactory(registry, httpFactory);

        await Should.ThrowAsync<Exception>(() => factory.ConnectAsync(
            "weather", clientOptions: new McpClientOptions { InitializationTimeout = TimeSpan.FromSeconds(2) },
            ct: TestContext.Current.CancellationToken));

        handler.IsDisposed.ShouldBeTrue();
    }

    private static NacosMcpServerDetail Server(string protocol = NacosMcpProtocol.Streamable) => new()
    {
        Name = "weather",
        Protocol = protocol,
        BackendEndpoints = [new() { Address = "127.0.0.1", Port = 8080 }],
    };

    private sealed class McpHttpHandler : HttpMessageHandler
    {
        private int _disposeCount;

        public ConcurrentQueue<JsonElement> ToolCalls { get; } = new();
        public ConcurrentQueue<string?> AuthorizationHeaders { get; } = new();
        public string? ExpectedAuthorization { get; init; }
        public bool FailInitialization { get; init; }
        public bool IsDisposed { get; private set; }
        public int DisposeCount => _disposeCount;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string? authorization = request.Headers.Authorization?.ToString();
            AuthorizationHeaders.Enqueue(authorization);
            if (ExpectedAuthorization is not null && authorization != ExpectedAuthorization)
            {
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            }

            if (request.Method != HttpMethod.Post)
            {
                return new HttpResponseMessage(HttpStatusCode.MethodNotAllowed);
            }

            JsonElement message = await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken);
            string? method = message.GetProperty("method").GetString();
            if (!message.TryGetProperty("id", out JsonElement id))
            {
                return new HttpResponseMessage(HttpStatusCode.Accepted);
            }

            if (FailInitialization)
            {
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            }

            if (method == "server/discover")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new
                    {
                        jsonrpc = "2.0", id, error = new { code = -32601, message = "Method not found" },
                    }),
                };
            }

            object result;
            switch (method)
            {
                case "initialize":
                    result = new
                    {
                        protocolVersion = message.GetProperty("params").GetProperty("protocolVersion").GetString(),
                        serverInfo = new { name = "test-mcp", version = "1.0" },
                        capabilities = new { tools = new { } },
                    };
                    break;
                case "tools/list":
                    result = new
                    {
                        tools = new[]
                        {
                            new
                            {
                                name = "echo",
                                description = "Echo a message",
                                inputSchema = new
                                {
                                    type = "object",
                                    properties = new { message = new { type = "string" } },
                                    required = new[] { "message" },
                                },
                            },
                        },
                    };
                    break;
                case "tools/call":
                    ToolCalls.Enqueue(message.Clone());
                    string? text = message.GetProperty("params").GetProperty("arguments").GetProperty("message").GetString();
                    result = new { content = new[] { new { type = "text", text = "Echo: " + text } } };
                    break;
                default:
                    result = new { };
                    break;
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { jsonrpc = "2.0", id, result }),
            };
        }

        protected override void Dispose(bool disposing)
        {
            Interlocked.Increment(ref _disposeCount);
            IsDisposed = true;
            base.Dispose(disposing);
        }
    }

    private sealed class AuthenticationHandler(HttpMessageHandler innerHandler) : DelegatingHandler(innerHandler)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "application-token");
            return base.SendAsync(request, cancellationToken);
        }
    }

    private sealed class ToolCallingChatClient : IChatClient
    {
        public int RequestCount { get; private set; }
        public FunctionResultContent? FunctionResult { get; private set; }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            RequestCount++;
            FunctionResult = messages.SelectMany(message => message.Contents).OfType<FunctionResultContent>().LastOrDefault();
            ChatMessage response = FunctionResult is null
                ? new ChatMessage(ChatRole.Assistant,
                    [new FunctionCallContent("echo-1", "echo", new Dictionary<string, object?> { ["message"] = "hello" })])
                : new ChatMessage(ChatRole.Assistant, "Echo completed");
            return Task.FromResult(new ChatResponse(response));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) =>
            serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

        public void Dispose()
        {
        }
    }
}
