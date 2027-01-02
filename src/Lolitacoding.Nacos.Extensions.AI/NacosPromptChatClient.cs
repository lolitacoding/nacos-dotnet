using System.Runtime.CompilerServices;
using Lolitacoding.Nacos.AI;
using Microsoft.Extensions.AI;

namespace Lolitacoding.Nacos.Extensions.AI;

/// <summary>Prepends a freshly read Nacos prompt to each chat request.</summary>
/// <remarks>Disposing the client disposes its inner chat client. The registry remains owned by its caller.</remarks>
public sealed class NacosPromptChatClient : DelegatingChatClient
{
    private readonly INacosPromptRegistry _prompts;
    private readonly string _promptKey;
    private readonly string? _version;
    private readonly string? _label;
    private readonly ChatRole _role;
    private readonly IReadOnlyDictionary<string, string?>? _arguments;

    /// <summary>Creates a client that reads and renders a prompt before each request.</summary>
    /// <param name="innerClient">The chat client to decorate.</param>
    /// <param name="prompts">The registry from which to read prompts.</param>
    /// <param name="promptKey">The prompt key.</param>
    /// <param name="options">The prompt selectors, message role and template arguments.</param>
    public NacosPromptChatClient(
        IChatClient innerClient,
        INacosPromptRegistry prompts,
        string promptKey,
        NacosPromptChatClientOptions? options = null)
        : base(innerClient)
    {
        ArgumentNullException.ThrowIfNull(prompts);
        ArgumentException.ThrowIfNullOrWhiteSpace(promptKey);

        _prompts = prompts;
        _promptKey = promptKey;
        _version = options?.Version;
        _label = options?.Label;
        _role = options?.Role ?? ChatRole.System;
        _arguments = options?.Arguments is { } arguments
            ? new Dictionary<string, string?>(arguments, StringComparer.Ordinal)
            : null;
    }

    /// <inheritdoc/>
    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        ChatMessage prompt = await ReadPromptAsync(cancellationToken);
        return await InnerClient.GetResponseAsync(messages.Prepend(prompt), options, cancellationToken);
    }

    /// <inheritdoc/>
    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        ChatMessage prompt = await ReadPromptAsync(cancellationToken);
        await foreach (ChatResponseUpdate update in
            InnerClient.GetStreamingResponseAsync(messages.Prepend(prompt), options, cancellationToken)
                .WithCancellation(cancellationToken))
        {
            yield return update;
        }
    }

    private Task<ChatMessage> ReadPromptAsync(CancellationToken cancellationToken) =>
        _prompts.GetChatMessageAsync(_promptKey, _arguments, _role, _version, _label, cancellationToken);
}
