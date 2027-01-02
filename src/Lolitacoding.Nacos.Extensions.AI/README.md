# Lolitacoding.Nacos.Extensions.AI

Connect the Nacos AI registry to `Microsoft.Extensions.AI` in .NET 11 applications. Render
registered prompts as `ChatMessage` objects, add a prompt to an `IChatClient` pipeline, and
discover remote MCP servers whose tools are executable `AIFunction` objects.

Version **0.3.0** uses the `Lolitacoding.Nacos` **0.3.0** core package. Install the adapter
with its exact version, and keep all `Lolitacoding.Nacos` packages at the same version:

```sh
dotnet add package Lolitacoding.Nacos.Extensions.AI --version 0.3.0
```

The package depends on `Lolitacoding.Nacos`, `Microsoft.Extensions.AI` and
`ModelContextProtocol.Core`. The application supplies its model provider through `IChatClient`.
Nacos registry access, resource models and subscriptions remain in the main package.

## Registration and remote tools

```csharp
using Lolitacoding.Nacos.Extensions.AI;
using Lolitacoding.Nacos.Extensions.DependencyInjection;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;

var services = new ServiceCollection();
services.AddNacos(options => options.ServerAddresses = ["http://127.0.0.1:8848"]);
services.AddNacosAI();

await using ServiceProvider provider = services.BuildServiceProvider();
NacosMcpClientFactory factory = provider.GetRequiredService<NacosMcpClientFactory>();
await using NacosMcpSession session = await factory.ConnectAsync("weather");
IList<McpClientTool> tools = await session.Client.ListToolsAsync();

// Each SDK tool inherits AIFunction and can be placed directly in ChatOptions.Tools.
var options = new ChatOptions { Tools = [.. tools] };
foreach (AIFunction tool in tools)
{
    Console.WriteLine($"{tool.Name}: {tool.Description}");
}
```

`AddNacosAI` reuses the shared client registered by `AddNacos` and can be called in either
registration order. It leaves connections idle until used and registers no hosted startup
service. The caller owns each `NacosMcpSession` returned by `ConnectAsync`. Its `Client`
property exposes the MCP SDK client. Keep the session alive while its tools may be invoked,
then dispose the session with `await using` to close both the SDK session and its HTTP
transport resources. Disposing a session leaves the shared Nacos client available.

The factory resolves a released server by name and optional version, prefers its frontend
endpoints and connects through MCP SSE (`mcp-sse`) or streamable HTTP (`mcp-streamable`).
Backend endpoints are a fallback for an unbridged server without frontend endpoints. It uses
the first endpoint in the selected list, with no automatic failover. The factory does not
launch local `stdio` processes or translate HTTP/Dubbo tools into MCP.
Registry changes take effect when the application explicitly opens a new session.

The endpoint's `Path` takes precedence over `RemoteServerConfig.ExportPath`. Path and query
components are applied separately, preserving existing percent escapes. A path containing
`?query` replaces the query in `Address`; a path without `?` retains that query, and a trailing
`?` clears it.

Configure the MCP HTTP client independently of the Nacos registry connection:

```csharp
services.AddHttpClient(NacosAIServiceCollectionExtensions.McpHttpClientName, client =>
{
    client.DefaultRequestHeaders.Add("X-Api-Key", "application-managed-key");
});
```

Use ordinary HTTP handlers for token renewal or other per-request behavior. Registry
authentication is configured through `NacosOptions`; MCP server credentials belong to the
MCP HTTP client or the discovered endpoint headers. A discovered header uses its explicit
value or registered default. Descriptors without either value are left to the application
HTTP client or authentication handlers, including headers marked as required.

## Render a registered prompt

```csharp
using Lolitacoding.Nacos.AI;
using Lolitacoding.Nacos.Extensions.AI;
using Microsoft.Extensions.AI;

NacosPrompt prompt = await ai.Prompt.GetPromptAsync("greeting", label: "stable");
ChatMessage message = prompt.ToChatMessage(
    new Dictionary<string, string?> { ["name"] = "Ada" });

// Or read and adapt in one call. Supply a role when the template is a user message.
ChatMessage userMessage = await ai.Prompt.GetChatMessageAsync(
    "question",
    new Dictionary<string, string?> { ["topic"] = "weather" },
    role: ChatRole.User,
    label: "stable");
```

Placeholders use `{{name}}` and ordinal, case-sensitive names. Non-null arguments override
the defaults in `NacosPrompt.Variables`. A null argument is treated as missing and uses its
registered default; an empty string is a valid override. Missing values raise
`ArgumentException`; a null template raises `InvalidOperationException`. Substitution runs
once, so braces inside an argument remain literal. `ToChatMessage` uses `ChatRole.System`
by default. `Render` returns just the rendered string. Version and label selection use the
registry rules.

## Add a prompt to an IChatClient pipeline

The following method accepts a model provider chosen by the application and composes the
prompt and tool invocation middleware around it:

```csharp
using Lolitacoding.Nacos.Extensions.AI;
using Microsoft.Extensions.AI;

static IChatClient CreateChatClient(IChatClient providerClient, IServiceProvider services) =>
    new ChatClientBuilder(providerClient)
        .UseNacosPrompt("assistant", options =>
        {
            options.Label = "stable";
            options.Arguments = new Dictionary<string, string?> { ["language"] = "English" };
        })
        .UseFunctionInvocation()
        .Build(services);

// Keep the MCP session alive until the response and any tool invocations have finished.
// chat is the pipeline returned above; tools come from session.Client.
// ChatResponse response = await chat.GetResponseAsync(
//     [new ChatMessage(ChatRole.User, "What is the weather in Hangzhou?")],
//     new ChatOptions { Tools = [.. tools] });
```

`UseNacosPrompt("assistant", configure)` resolves `INacosAIClient.Prompt` from the service
provider passed to the builder. To supply a registry directly, construct
`NacosPromptChatClient` around the inner client. The composed client owns its inner provider.
Both normal and streaming requests read the selected prompt before the model call and prepend a rendered
message to the request. Moving a label changes the next request. Read/render failures and
cancellation propagate to the caller.

## Native AOT and trimming

The adapter enables `IsAotCompatible`, `IsTrimmable` and their build analyzers. Its supported
path includes delegate-based DI registration, HTTP registry reads, prompt rendering and
middleware, MCP session ownership, dynamic JSON tool schemas and executable MCP tools. The
SDKs supply generated serialization contracts for their protocol and chat types.

Use JSON values for dynamic tool arguments in a reflection-disabled application:

```csharp
using System.Text.Json;
using Microsoft.Extensions.AI;

using JsonDocument input = JsonDocument.Parse("{\"city\":\"Hangzhou\"}");
var arguments = new AIFunctionArguments
{
    ["city"] = input.RootElement.GetProperty("city").Clone(),
};
object? result = await tools[0].InvokeAsync(arguments);
```

An MCP tool's schema remains JSON; discovering a new schema does not require generating CLR
types at runtime. `JsonElement` arguments use the SDK's JSON path. If an application passes
custom CLR objects as argument values, register generated serialization contracts through
`RequestOptions.JsonSerializerOptions` when listing tools; those options follow the returned
tools into invocation. See the [configuration reference](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/configuration.md#ai-serialization-under-native-aot).

The [AOT smoke sample](https://github.com/lolitacoding/nacos-dotnet/tree/main/samples/Sample.ExtensionsAI.Aot)
runs without external Nacos, MCP or model services. It disables JSON reflection and exercises
the core HTTP serialization path, MCP initialization, tool discovery and invocation, plus
normal function invocation and normal/streaming prompt middleware. Publish and run it for
the target platform to check these paths. The separate Host-based sample demonstrates regular
application usage; use the dedicated AOT sample for the supported publication setup.

The model provider, application-defined tools and custom DTO serialization must also support
Native AOT. Adding this adapter does not establish AOT compatibility for those components.

## Documentation

- [Runnable sample](https://github.com/lolitacoding/nacos-dotnet/tree/main/samples/Sample.ExtensionsAI)
- [AOT smoke sample](https://github.com/lolitacoding/nacos-dotnet/tree/main/samples/Sample.ExtensionsAI.Aot)
- [Quick start](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/quickstart.md#12-use-microsoftextensionsai)
- [Configuration reference](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/configuration.md#microsoft-extensions-ai)
- [AI registry API](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/quickstart.md#11-use-the-ai-registry)

## License

[Apache-2.0](https://github.com/lolitacoding/nacos-dotnet/blob/main/LICENSE).
