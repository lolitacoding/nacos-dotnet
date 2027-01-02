using System.Runtime.CompilerServices;
using Lolitacoding.Nacos.AI;
using Lolitacoding.Nacos.Extensions.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Lolitacoding.Nacos.Tests.ExtensionsAI;

public sealed class NacosPromptChatClientTests
{
    [Fact]
    public async Task GetResponseAsync_RefreshesThePromptAndPreservesCallerMessagesAndOptions()
    {
        INacosPromptRegistry prompts = Substitute.For<INacosPromptRegistry>();
        CancellationToken ct = TestContext.Current.CancellationToken;
        prompts.GetPromptAsync("support", null, "stable", ct).Returns(
            new NacosPrompt { Template = "First instructions for {{name}}" },
            new NacosPrompt { Template = "Updated instructions for {{name}}" });
        using var inner = new RecordingChatClient();
        using var client = new NacosPromptChatClient(inner, prompts, "support", new()
        {
            Label = "stable",
            Arguments = new Dictionary<string, string?> { ["name"] = "Ada" },
        });
        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, "Application instructions"),
            new(ChatRole.User, "Help me"),
        };
        var options = new ChatOptions { ModelId = "test-model" };

        ChatResponse response = await client.GetResponseAsync(messages, options, ct);
        response.ShouldBeSameAs(inner.Response);
        inner.Messages[0].Text.ShouldBe("First instructions for Ada");
        inner.Messages[0].Role.ShouldBe(ChatRole.System);
        inner.Messages.Skip(1).ShouldBe(messages);
        inner.Options.ShouldBeSameAs(options);
        inner.CancellationToken.ShouldBe(ct);
        messages.Count.ShouldBe(2);

        await client.GetResponseAsync(messages, options, ct);
        inner.Messages[0].Text.ShouldBe("Updated instructions for Ada");
        await prompts.Received(2).GetPromptAsync("support", null, "stable", ct);
    }

    [Fact]
    public async Task GetStreamingResponseAsync_ReadsThePromptOnEnumerationAndForwardsUpdates()
    {
        INacosPromptRegistry prompts = Substitute.For<INacosPromptRegistry>();
        CancellationToken ct = TestContext.Current.CancellationToken;
        prompts.GetPromptAsync("support", "2", null, ct).Returns(new NacosPrompt
        {
            Template = "Instructions",
        });
        using var inner = new RecordingChatClient();
        using var client = new NacosPromptChatClient(inner, prompts, "support", new()
        {
            Version = "2",
            Role = new ChatRole("developer"),
        });
        ChatMessage[] messages = [new(ChatRole.User, "Hello")];
        var options = new ChatOptions { ModelId = "streaming-model" };

        IAsyncEnumerable<ChatResponseUpdate> stream = client.GetStreamingResponseAsync(messages, options, ct);
        prompts.ReceivedCalls().ShouldBeEmpty();
        var updates = new List<ChatResponseUpdate>();
        await foreach (ChatResponseUpdate update in stream.WithCancellation(ct))
        {
            updates.Add(update);
        }

        updates.Single().ShouldBeSameAs(inner.Update);
        inner.Messages[0].Text.ShouldBe("Instructions");
        inner.Messages[0].Role.ShouldBe(new ChatRole("developer"));
        inner.Messages[1].ShouldBeSameAs(messages[0]);
        inner.Options.ShouldBeSameAs(options);
        inner.CancellationToken.ShouldBe(ct);
    }

    [Fact]
    public async Task Constructor_CopiesOptionsAndArguments()
    {
        INacosPromptRegistry prompts = Substitute.For<INacosPromptRegistry>();
        CancellationToken ct = TestContext.Current.CancellationToken;
        prompts.GetPromptAsync("support", "1", null, ct).Returns(new NacosPrompt
        {
            Template = "Hello {{name}}",
        });
        var arguments = new Dictionary<string, string?> { ["name"] = "Ada" };
        var promptOptions = new NacosPromptChatClientOptions { Version = "1", Arguments = arguments };
        using var inner = new RecordingChatClient();
        using var client = new NacosPromptChatClient(inner, prompts, "support", promptOptions);
        promptOptions.Version = "2";
        promptOptions.Role = ChatRole.User;
        arguments["name"] = "Grace";

        await client.GetResponseAsync([new(ChatRole.User, "Hello")], cancellationToken: ct);

        inner.Messages[0].Text.ShouldBe("Hello Ada");
        inner.Messages[0].Role.ShouldBe(ChatRole.System);
    }

    [Fact]
    public async Task GetResponseAsync_DoesNotCallTheModelWhenThePromptCannotBeRead()
    {
        INacosPromptRegistry prompts = Substitute.For<INacosPromptRegistry>();
        CancellationToken ct = TestContext.Current.CancellationToken;
        var failure = new InvalidOperationException("Prompt no longer exists");
        prompts.GetPromptAsync("support", null, null, ct).Returns(Task.FromException<NacosPrompt>(failure));
        using var inner = new RecordingChatClient();
        using var client = new NacosPromptChatClient(inner, prompts, "support");

        (await Should.ThrowAsync<InvalidOperationException>(() =>
            client.GetResponseAsync([new(ChatRole.User, "Hello")], cancellationToken: ct)))
            .ShouldBeSameAs(failure);

        inner.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task GetResponseAsync_DoesNotCallTheModelWhenRenderingFails()
    {
        INacosPromptRegistry prompts = Substitute.For<INacosPromptRegistry>();
        CancellationToken ct = TestContext.Current.CancellationToken;
        prompts.GetPromptAsync("support", null, null, ct).Returns(new NacosPrompt
        {
            Template = "Hello {{missing}}",
        });
        using var inner = new RecordingChatClient();
        using var client = new NacosPromptChatClient(inner, prompts, "support");

        await Should.ThrowAsync<ArgumentException>(() =>
            client.GetResponseAsync([new(ChatRole.User, "Hello")], cancellationToken: ct));

        inner.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task UseNacosPrompt_ResolvesTheSharedAIRegistryFromDependencyInjection()
    {
        INacosPromptRegistry prompts = Substitute.For<INacosPromptRegistry>();
        INacosAIClient ai = Substitute.For<INacosAIClient>();
        ai.Prompt.Returns(prompts);
        CancellationToken ct = TestContext.Current.CancellationToken;
        prompts.GetPromptAsync("support", null, "stable", ct).Returns(new NacosPrompt
        {
            Template = "From DI",
        });
        var services = new ServiceCollection();
        services.AddSingleton(ai);
        using ServiceProvider provider = services.BuildServiceProvider();
        using var inner = new RecordingChatClient();
        using IChatClient client = inner.AsBuilder()
            .UseNacosPrompt("support", options => options.Label = "stable")
            .Build(provider);

        await client.GetResponseAsync([new(ChatRole.User, "Hello")], cancellationToken: ct);

        inner.Messages[0].Text.ShouldBe("From DI");
    }

    [Fact]
    public void Dispose_DisposesTheInnerChatClient()
    {
        INacosPromptRegistry prompts = Substitute.For<INacosPromptRegistry>();
        var inner = new RecordingChatClient();
        var client = new NacosPromptChatClient(inner, prompts, "support");

        client.Dispose();

        inner.Disposed.ShouldBeTrue();
    }

    private sealed class RecordingChatClient : IChatClient
    {
        internal ChatResponse Response { get; } = new(new ChatMessage(ChatRole.Assistant, "Response"));
        internal ChatResponseUpdate Update { get; } = new(ChatRole.Assistant, "Update");
        internal ChatMessage[] Messages { get; private set; } = [];
        internal ChatOptions? Options { get; private set; }
        internal CancellationToken CancellationToken { get; private set; }
        internal int Calls { get; private set; }
        internal bool Disposed { get; private set; }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Record(messages, options, cancellationToken);
            return Task.FromResult(Response);
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Record(messages, options, cancellationToken);
            await Task.CompletedTask;
            yield return Update;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) =>
            serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

        public void Dispose() => Disposed = true;

        private void Record(IEnumerable<ChatMessage> messages, ChatOptions? options, CancellationToken cancellationToken)
        {
            Calls++;
            Messages = messages.ToArray();
            Options = options;
            CancellationToken = cancellationToken;
        }
    }
}
