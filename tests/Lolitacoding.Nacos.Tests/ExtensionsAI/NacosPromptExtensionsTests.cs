using Lolitacoding.Nacos.AI;
using Lolitacoding.Nacos.Extensions.AI;
using Microsoft.Extensions.AI;
using NSubstitute;

namespace Lolitacoding.Nacos.Tests.ExtensionsAI;

public sealed class NacosPromptExtensionsTests
{
    [Fact]
    public void Render_UsesArgumentsAndDefaultsWithoutMutatingThePrompt()
    {
        var prompt = new NacosPrompt
        {
            Template = "Hello {{ name }} from {{company}}! {{name}}",
            Variables =
            [
                new NacosPromptVariable { Name = "name", DefaultValue = "friend" },
                new NacosPromptVariable { Name = "company", DefaultValue = "Nacos" },
            ],
        };
        var arguments = new Dictionary<string, string?> { ["name"] = "Ada" };

        prompt.Render(arguments).ShouldBe("Hello Ada from Nacos! Ada");
        prompt.Template.ShouldBe("Hello {{ name }} from {{company}}! {{name}}");
        prompt.Variables[0].DefaultValue.ShouldBe("friend");
        arguments.Count.ShouldBe(1);
    }

    [Fact]
    public void Render_DoesNotInterpretInsertedValuesAsTemplates()
    {
        var prompt = new NacosPrompt { Template = "{{first}} and {{second}}" };

        prompt.Render(new Dictionary<string, string?>
        {
            ["first"] = "{{second}}",
            ["second"] = @"$1 \ a {literal}",
        }).ShouldBe(@"{{second}} and $1 \ a {literal}");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("NAME")]
    public void Render_RejectsMissingValuesEvenWithoutVariableMetadata(string? suppliedName)
    {
        var prompt = new NacosPrompt { Template = "Hello {{name}}" };
        var arguments = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (suppliedName is not null)
        {
            arguments[suppliedName] = "Ada";
        }

        ArgumentException error = Should.Throw<ArgumentException>(() => prompt.Render(arguments));
        error.ParamName.ShouldBe("arguments");
        error.Message.ShouldContain("name");
    }

    [Fact]
    public void Render_UsesADefaultForANullArgumentAndAllowsEmptyValues()
    {
        var prompt = new NacosPrompt
        {
            Template = "{{name}}/{{suffix}}",
            Variables = [new NacosPromptVariable { Name = "name", DefaultValue = "friend" }],
        };

        prompt.Render(new Dictionary<string, string?>
        {
            ["name"] = null,
            ["suffix"] = "",
        }).ShouldBe("friend/");
    }

    [Theory]
    [InlineData("")]
    [InlineData("plain text")]
    [InlineData("JSON: { \"key\": 42 }")]
    [InlineData("unfinished {{name")]
    [InlineData("empty {{ }} braces")]
    public void Render_PreservesLiteralText(string template)
    {
        new NacosPrompt { Template = template }.Render().ShouldBe(template);
    }

    [Fact]
    public void Render_RejectsAnAbsentTemplate()
    {
        Should.Throw<InvalidOperationException>(() => new NacosPrompt().Render());
    }

    [Fact]
    public void ToChatMessage_DefaultsToSystemAndAllowsAnotherRole()
    {
        var prompt = new NacosPrompt { Template = "Follow these instructions." };

        ChatMessage system = prompt.ToChatMessage();
        system.Role.ShouldBe(ChatRole.System);
        system.Text.ShouldBe(prompt.Template);
        prompt.ToChatMessage(role: ChatRole.User).Role.ShouldBe(ChatRole.User);
    }

    [Fact]
    public async Task GetChatMessageAsync_ForwardsSelectorsAndCancellation()
    {
        INacosPromptRegistry prompts = Substitute.For<INacosPromptRegistry>();
        CancellationToken ct = TestContext.Current.CancellationToken;
        prompts.GetPromptAsync("greeting", "2", "stable", ct).Returns(new NacosPrompt
        {
            Template = "Hello {{name}}",
        });

        ChatMessage message = await prompts.GetChatMessageAsync(
            "greeting",
            new Dictionary<string, string?> { ["name"] = "Ada" },
            ChatRole.User,
            "2",
            "stable",
            ct);

        message.Role.ShouldBe(ChatRole.User);
        message.Text.ShouldBe("Hello Ada");
        await prompts.Received(1).GetPromptAsync("greeting", "2", "stable", ct);
    }

    [Fact]
    public async Task GetChatMessageAsync_DoesNotReadAfterCancellation()
    {
        INacosPromptRegistry prompts = Substitute.For<INacosPromptRegistry>();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() =>
            prompts.GetChatMessageAsync("greeting", ct: cancellation.Token));

        prompts.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task GetChatMessageAsync_ObservesCancellationEvenWhenTheRegistryCompletesTheRead()
    {
        INacosPromptRegistry prompts = Substitute.For<INacosPromptRegistry>();
        using var cancellation = new CancellationTokenSource();
        var read = new TaskCompletionSource<NacosPrompt>(TaskCreationOptions.RunContinuationsAsynchronously);
        prompts.GetPromptAsync("greeting", null, null, cancellation.Token).Returns(read.Task);
        Task<ChatMessage> message = prompts.GetChatMessageAsync("greeting", ct: cancellation.Token);

        await cancellation.CancelAsync();
        read.SetResult(new NacosPrompt { Template = "Hello" });

        await Should.ThrowAsync<OperationCanceledException>(() => message);
    }
}
