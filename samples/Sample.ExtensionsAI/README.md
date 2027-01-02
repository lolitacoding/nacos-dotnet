# Microsoft.Extensions.AI sample

Read a Nacos prompt as a `ChatMessage`, discover a remote MCP server, and list its executable
`AIFunction` tools. This sample uses `Lolitacoding.Nacos.Extensions.AI` without a model provider
or model API credentials.

Use Nacos 3.2.0 or later and publish a `greeting` prompt containing `Hello {{name}}`. Register
a reachable MCP server named `weather` using SSE (`mcp-sse`) or streamable HTTP
(`mcp-streamable`), including its address and export path.

```sh
dotnet run --project samples/Sample.ExtensionsAI -- \
  --Nacos:ServerAddress http://127.0.0.1:8848 \
  --Nacos:McpServer weather \
  --Nacos:Prompt greeting \
  --Prompt:Name Ada
```

The executable renders the prompt, connects to the discovered MCP endpoint and lists tools
through `NacosMcpSession.Client`. Disposing the returned session closes its SDK client and
HTTP transport resources. `AddNacosAI()` activates connections on demand.

To call a model, supply an `IChatClient` from your chosen provider, compose
`UseNacosPrompt(...).UseFunctionInvocation()` and pass the tools in `ChatOptions.Tools`.
Keep the MCP session alive until model streaming and tool execution finish. See the
[package README](../../src/Lolitacoding.Nacos.Extensions.AI/README.md) for the complete pipeline
example and the named HTTP client used for MCP credentials.

For Native AOT and trimming, use the dedicated
[Sample.ExtensionsAI.Aot](../Sample.ExtensionsAI.Aot/README.md). It configures publication
and exercises the adapter with JSON reflection disabled, using deterministic HTTP handlers
without external services. Custom model providers and CLR argument types need their own
AOT-compatible implementation and generated JSON contracts.
