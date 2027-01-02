using Microsoft.Extensions.AI;

namespace Lolitacoding.Nacos.Extensions.AI;

/// <summary>Configures the prompt added to each chat request.</summary>
public sealed class NacosPromptChatClientOptions
{
    /// <summary>Gets or sets the version to read, or null to let Nacos resolve it.</summary>
    public string? Version { get; set; }

    /// <summary>Gets or sets the label to resolve when no version is specified.</summary>
    public string? Label { get; set; }

    /// <summary>Gets or sets the role of the added message. The default is system.</summary>
    public ChatRole Role { get; set; } = ChatRole.System;

    /// <summary>Gets or sets template arguments, with defaults taken from prompt metadata.</summary>
    /// <remarks>The client copies the dictionary when it is constructed.</remarks>
    public IReadOnlyDictionary<string, string?>? Arguments { get; set; }
}
