using Lolitacoding.Nacos.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace Lolitacoding.Nacos.Extensions.AI;

/// <summary>Adds Nacos prompt rendering to a chat client pipeline.</summary>
public static class NacosPromptChatClientBuilderExtensions
{
    /// <summary>Prepends a Nacos prompt using the AI registry registered in dependency injection.</summary>
    /// <param name="builder">The chat client builder.</param>
    /// <param name="promptKey">The prompt key.</param>
    /// <param name="configure">An optional delegate configuring the prompt.</param>
    /// <returns>The same builder so calls can be chained.</returns>
    /// <remarks>The service provider must contain <see cref="INacosAIClient"/>, for example from <c>AddNacosAI</c>.</remarks>
    public static ChatClientBuilder UseNacosPrompt(
        this ChatClientBuilder builder,
        string promptKey,
        Action<NacosPromptChatClientOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(promptKey);
        var options = new NacosPromptChatClientOptions();
        configure?.Invoke(options);
        return builder.Use((innerClient, services) => new NacosPromptChatClient(
            innerClient, services.GetRequiredService<INacosAIClient>().Prompt, promptKey, options));
    }
}
