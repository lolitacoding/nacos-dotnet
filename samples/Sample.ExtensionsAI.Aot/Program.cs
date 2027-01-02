using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Lolitacoding.Nacos;
using Lolitacoding.Nacos.AI;
using Lolitacoding.Nacos.Client;
using Lolitacoding.Nacos.Extensions.AI;
using Lolitacoding.Nacos.Extensions.DependencyInjection;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;

namespace Sample.ExtensionsAI.Aot;

internal static class Program
{
    private static async Task Main()
    {
        SmokeCheck.Require(!JsonSerializer.IsReflectionEnabledByDefault, "Reflection-based JSON serialization must be disabled.");
        using var http = new SmokeHttpClientFactory();
        var services = new ServiceCollection();
        services.AddNacos(options =>
        {
            options.ServerAddresses = ["http://registry.example:8848"];
            options.AppName = "extensions-ai-aot-smoke";
            options.AI.TransportMode = NacosAITransportMode.Http;
        });
        services.AddNacosAI();
        services.AddSingleton<IHttpClientFactory>(http);

        await using (ServiceProvider provider = services.BuildServiceProvider())
        {
            INacosAIClient ai = provider.GetRequiredService<INacosAIClient>();
            SmokeCheck.Require(ReferenceEquals(ai, provider.GetRequiredService<NacosClient>().AI), "The AI registry must use the shared Nacos client.");
            NacosPrompt prompt = await ai.Prompt.GetPromptAsync("greeting");
            SmokeCheck.Require(prompt.Render() == "Hello world!", "Prompt defaults were not rendered.");
            SmokeCheck.Require(prompt.ToChatMessage().Role == ChatRole.System, "Prompt messages must default to the system role.");

            NacosMcpClientFactory factory = provider.GetRequiredService<NacosMcpClientFactory>();
            await using (NacosMcpSession session = await factory.ConnectAsync("echo-service"))
            {
                IList<McpClientTool> tools = await session.Client.ListToolsAsync();
                SmokeCheck.Require(tools.Count == 1 && tools[0].Name == "echo", "MCP tool discovery failed.");
                using JsonDocument arguments = JsonDocument.Parse("""{"message":"hello"}""");
                object? result = await tools[0].InvokeAsync(new AIFunctionArguments
                {
                    ["message"] = arguments.RootElement.GetProperty("message").Clone(),
                });
                SmokeCheck.Require(SmokeCheck.ToolText(result) == "Echo: hello", "Direct AIFunction invocation failed.");

                var model = new SmokeChatClient();
                using (IChatClient chat = new ChatClientBuilder(model)
                    .UseNacosPrompt("greeting", options => options.Arguments =
                        new Dictionary<string, string?> { ["name"] = "Developer" })
                    .UseFunctionInvocation()
                    .Build(provider))
                {
                    ChatResponse response = await chat.GetResponseAsync(
                        [new ChatMessage(ChatRole.User, "Echo hello")],
                        new ChatOptions { Tools = [.. tools] });
                    SmokeCheck.Require(response.Text == "Echo: hello", "The function invocation pipeline returned an unexpected result.");
                    SmokeCheck.Require(model.ResponseCalls == 2, "The function invocation pipeline did not perform its tool round trip.");

                    var streamed = new StringBuilder();
                    await foreach (ChatResponseUpdate update in chat.GetStreamingResponseAsync(
                        [new ChatMessage(ChatRole.User, "Greet me")]))
                    {
                        streamed.Append(update.Text);
                    }

                    SmokeCheck.Require(streamed.ToString() == "Hello Developer!", "The streaming prompt pipeline failed.");
                    SmokeCheck.Require(http.Registry.PromptReads == 3, "The middleware did not fetch a fresh prompt for each request.");
                    SmokeCheck.Require(http.Mcp.ToolCalls == 2, "Expected direct and automatic MCP tool invocations.");
                }

                SmokeCheck.Require(model.IsDisposed, "Disposing the chat pipeline must dispose the model client.");
                await session.DisposeAsync();
                await session.DisposeAsync();
                SmokeCheck.Require(http.Mcp.IsDisposed, "Disposing the MCP session must release its HTTP client.");
            }

            SmokeCheck.Require(!http.Registry.IsDisposed, "The MCP session must not dispose the Nacos registry connection.");
        }

        SmokeCheck.Require(http.Registry.IsDisposed, "Disposing the service provider must release the shared Nacos HTTP client.");
        Console.WriteLine($"Extensions.AI smoke passed. IsDynamicCodeSupported={RuntimeFeature.IsDynamicCodeSupported}; JsonSerializer.IsReflectionEnabledByDefault={JsonSerializer.IsReflectionEnabledByDefault}.");
    }
}

internal static class SmokeCheck
{
    public static string ToolText(object? result) => result switch
    {
        TextContent text => text.Text,
        IEnumerable<AIContent> content => content.OfType<TextContent>().Single().Text,
        _ => throw new InvalidOperationException("An unexpected MCP result content type was returned."),
    };

    public static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
