using Lolitacoding.Nacos.AI;
using Lolitacoding.Nacos.Extensions.AI;
using Lolitacoding.Nacos.Extensions.DependencyInjection;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;

// Publish a prompt and a remote SSE/streamable HTTP MCP server in the Nacos console first.
// This sample reads the prompt and lists tools; the application can supply any IChatClient
// provider to invoke those tools through Microsoft.Extensions.AI.
HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
string serverAddress = builder.Configuration["Nacos:ServerAddress"] ?? "http://127.0.0.1:8848";
string mcpServerName = builder.Configuration["Nacos:McpServer"] ?? "weather";
string promptKey = builder.Configuration["Nacos:Prompt"] ?? "greeting";
string userName = builder.Configuration["Prompt:Name"] ?? "Ada";

builder.Services.AddNacos(options => options.ServerAddresses = [serverAddress]);
builder.Services.AddNacosAI();

using IHost host = builder.Build();
ILogger logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Sample.ExtensionsAI");
INacosAIClient ai = host.Services.GetRequiredService<INacosAIClient>();
NacosMcpClientFactory factory = host.Services.GetRequiredService<NacosMcpClientFactory>();
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));

ChatMessage message = await ai.Prompt.GetChatMessageAsync(
    promptKey,
    new Dictionary<string, string?> { ["name"] = userName },
    ct: timeout.Token);
logger.LogInformation("Rendered {Role} prompt: {Text}", message.Role, message.Text);

// Keep this caller-owned session alive while using any of its AIFunction tools.
await using NacosMcpSession session = await factory.ConnectAsync(mcpServerName, ct: timeout.Token);
IList<McpClientTool> tools = await session.Client.ListToolsAsync(cancellationToken: timeout.Token);
foreach (AIFunction tool in tools)
{
    logger.LogInformation("Discovered executable tool {Name}: {Description}", tool.Name, tool.Description);
}

var chatOptions = new ChatOptions { Tools = [.. tools] };
logger.LogInformation(
    "Ready to pass {Count} tool(s) to the application IChatClient through ChatOptions.Tools.",
    chatOptions.Tools.Count);
