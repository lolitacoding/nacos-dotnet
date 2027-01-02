using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace Sample.ExtensionsAI.Aot;

internal sealed class SmokeChatClient : IChatClient
{
    public int ResponseCalls { get; private set; }
    public bool IsDisposed { get; private set; }

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        List<ChatMessage> input = [.. messages];
        ValidatePrompt(input);
        ResponseCalls++;
        FunctionResultContent? result = input.SelectMany(message => message.Contents)
            .OfType<FunctionResultContent>().LastOrDefault();
        if (result is not null)
        {
            SmokeCheck.Require(SmokeCheck.ToolText(result.Result) == "Echo: hello", "The model did not receive the MCP tool result.");
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "Echo: hello")));
        }

        SmokeCheck.Require(options?.Tools?.Any(tool => tool is AIFunction { Name: "echo" }) == true, "The model did not receive the executable MCP tool.");
        using JsonDocument arguments = JsonDocument.Parse("""{"message":"hello"}""");
        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant,
        [
            new FunctionCallContent("echo-1", "echo", new Dictionary<string, object?>
            {
                ["message"] = arguments.RootElement.GetProperty("message").Clone(),
            }),
        ])));
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        List<ChatMessage> input = [.. messages];
        ValidatePrompt(input);
        await Task.Yield();
        yield return new ChatResponseUpdate(ChatRole.Assistant, input[0].Text);
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose() => IsDisposed = true;

    private static void ValidatePrompt(List<ChatMessage> input)
    {
        SmokeCheck.Require(input.Count >= 2 && input[0].Role == ChatRole.System && input[0].Text == "Hello Developer!",
            "The chat request did not contain the rendered Nacos system prompt.");
    }
}
