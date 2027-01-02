using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Lolitacoding.Nacos.Extensions.AI;
using Lolitacoding.Nacos.Extensions.DependencyInjection;

namespace Sample.ExtensionsAI.Aot;

internal sealed class SmokeHttpClientFactory : IHttpClientFactory, IDisposable
{
    public RegistryHttpHandler Registry { get; } = new();
    public McpHttpHandler Mcp { get; } = new();

    public HttpClient CreateClient(string name)
    {
        if (name == NacosServiceCollectionExtensions.HttpClientName)
        {
            return new HttpClient(Registry);
        }

        SmokeCheck.Require(name == NacosAIServiceCollectionExtensions.McpHttpClientName, "An unexpected HTTP client was requested.");
        var client = new HttpClient(Mcp);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "smoke-token");
        return client;
    }

    public void Dispose()
    {
        Registry.Dispose();
        Mcp.Dispose();
    }
}

internal sealed class RegistryHttpHandler : HttpMessageHandler
{
    public int PromptReads { get; private set; }
    public bool IsDisposed { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SmokeCheck.Require(request.Method == HttpMethod.Get, "The Nacos smoke registry only supports reads.");
        string path = request.RequestUri!.AbsolutePath;
        if (path.EndsWith("/v3/client/ai/prompt", StringComparison.Ordinal))
        {
            PromptReads++;
            return Task.FromResult(JsonResponse("""
                {"code":0,"message":"success","data":{"promptKey":"greeting","version":"1.0","template":"Hello {{name}}!","variables":[{"name":"name","defaultValue":"world"}]}}
                """));
        }

        SmokeCheck.Require(path.EndsWith("/v3/client/ai/mcp", StringComparison.Ordinal), "The sample attempted an unexpected registry operation.");
        return Task.FromResult(JsonResponse("""
            {"code":0,"message":"success","data":{"name":"echo-service","protocol":"mcp-streamable","frontendEndpoints":[{"address":"https://mcp.example/mcp","headers":[{"name":"Authorization","isRequired":true}]}]}}
            """));
    }

    protected override void Dispose(bool disposing)
    {
        IsDisposed = true;
        base.Dispose(disposing);
    }

    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
    };
}

internal sealed class McpHttpHandler : HttpMessageHandler
{
    public int ToolCalls { get; private set; }
    public bool IsDisposed { get; private set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        SmokeCheck.Require(request.Headers.Authorization?.ToString() == "Bearer smoke-token", "Application MCP credentials were not forwarded.");
        if (request.Method != HttpMethod.Post)
        {
            return new HttpResponseMessage(HttpStatusCode.MethodNotAllowed);
        }

        using JsonDocument document = await JsonDocument.ParseAsync(
            await request.Content!.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        JsonElement message = document.RootElement;
        if (!message.TryGetProperty("id", out JsonElement id))
        {
            return new HttpResponseMessage(HttpStatusCode.Accepted);
        }

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", "2.0");
            writer.WritePropertyName("id");
            id.WriteTo(writer);
            string? method = message.GetProperty("method").GetString();
            writer.WritePropertyName(method == "server/discover" ? "error" : "result");
            switch (method)
            {
                case "server/discover":
                    writer.WriteStartObject();
                    writer.WriteNumber("code", -32601);
                    writer.WriteString("message", "Method not found");
                    writer.WriteEndObject();
                    break;
                case "initialize":
                    writer.WriteStartObject();
                    writer.WriteString("protocolVersion", message.GetProperty("params").GetProperty("protocolVersion").GetString());
                    writer.WritePropertyName("serverInfo");
                    writer.WriteStartObject();
                    writer.WriteString("name", "aot-smoke-mcp");
                    writer.WriteString("version", "1.0");
                    writer.WriteEndObject();
                    writer.WritePropertyName("capabilities");
                    writer.WriteStartObject();
                    writer.WritePropertyName("tools");
                    writer.WriteStartObject();
                    writer.WriteEndObject();
                    writer.WriteEndObject();
                    writer.WriteEndObject();
                    break;
                case "tools/list":
                    using (JsonDocument tools = JsonDocument.Parse("""
                        {"tools":[{"name":"echo","description":"Echo a message","inputSchema":{"type":"object","properties":{"message":{"type":"string"}},"required":["message"]}}]}
                        """))
                    {
                        tools.RootElement.WriteTo(writer);
                    }
                    break;
                case "tools/call":
                    ToolCalls++;
                    SmokeCheck.Require(message.GetProperty("params").GetProperty("name").GetString() == "echo", "An unexpected MCP tool was called.");
                    string? text = message.GetProperty("params").GetProperty("arguments").GetProperty("message").GetString();
                    writer.WriteStartObject();
                    writer.WritePropertyName("content");
                    writer.WriteStartArray();
                    writer.WriteStartObject();
                    writer.WriteString("type", "text");
                    writer.WriteString("text", "Echo: " + text);
                    writer.WriteEndObject();
                    writer.WriteEndArray();
                    writer.WriteEndObject();
                    break;
                default:
                    throw new InvalidOperationException("An unexpected MCP method was called.");
            }
            writer.WriteEndObject();
        }

        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(buffer.ToArray())
            {
                Headers = { ContentType = new MediaTypeHeaderValue("application/json") },
            },
        };
    }

    protected override void Dispose(bool disposing)
    {
        IsDisposed = true;
        base.Dispose(disposing);
    }
}
