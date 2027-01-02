using System.Text;
using Lolitacoding.Nacos.AI;
using Microsoft.Extensions.AI;

namespace Lolitacoding.Nacos.Extensions.AI;

/// <summary>Renders Nacos prompt templates as text and chat messages.</summary>
public static class NacosPromptExtensions
{
    /// <summary>Replaces the template's <c>{{name}}</c> placeholders with arguments or defaults.</summary>
    /// <param name="prompt">The resolved prompt.</param>
    /// <param name="arguments">Values keyed by ordinal, case-sensitive variable names.</param>
    /// <returns>The rendered template.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="prompt"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The prompt has no template.</exception>
    /// <exception cref="ArgumentException">A placeholder has neither an argument nor a default.</exception>
    /// <remarks>Values are inserted once and are never interpreted as another template.</remarks>
    public static string Render(
        this NacosPrompt prompt,
        IReadOnlyDictionary<string, string?>? arguments = null)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        string template = prompt.Template
            ?? throw new InvalidOperationException("The Nacos prompt has no template.");

        var values = arguments is null
            ? new Dictionary<string, string?>(StringComparer.Ordinal)
            : new Dictionary<string, string?>(arguments, StringComparer.Ordinal);

        foreach (NacosPromptVariable variable in prompt.Variables ?? [])
        {
            if (!string.IsNullOrWhiteSpace(variable.Name) && variable.DefaultValue is not null &&
                (!values.TryGetValue(variable.Name, out string? value) || value is null))
            {
                values[variable.Name] = variable.DefaultValue;
            }
        }

        var rendered = new StringBuilder(template.Length);
        int offset = 0;
        while (offset < template.Length)
        {
            int start = template.IndexOf("{{", offset, StringComparison.Ordinal);
            int end = start < 0 ? -1 : template.IndexOf("}}", start + 2, StringComparison.Ordinal);
            if (end < 0)
            {
                rendered.Append(template, offset, template.Length - offset);
                break;
            }

            rendered.Append(template, offset, start - offset);
            string name = template[(start + 2)..end].Trim();
            if (name.Length == 0)
            {
                rendered.Append(template, start, end + 2 - start);
            }
            else if (values.TryGetValue(name, out string? value) && value is not null)
            {
                rendered.Append(value);
            }
            else
            {
                throw new ArgumentException(
                    $"No value or default was supplied for prompt variable '{name}'.",
                    nameof(arguments));
            }

            offset = end + 2;
        }

        return rendered.ToString();
    }

    /// <summary>Renders a resolved prompt as a chat message.</summary>
    /// <param name="prompt">The resolved prompt.</param>
    /// <param name="arguments">Template arguments, with defaults taken from prompt metadata.</param>
    /// <param name="role">The message role, or null for a system message.</param>
    /// <returns>A new message containing the rendered prompt.</returns>
    public static ChatMessage ToChatMessage(
        this NacosPrompt prompt,
        IReadOnlyDictionary<string, string?>? arguments = null,
        ChatRole? role = null) => new(role ?? ChatRole.System, prompt.Render(arguments));

    /// <summary>Reads a prompt version from Nacos and renders it as a chat message.</summary>
    /// <param name="prompts">The prompt registry.</param>
    /// <param name="promptKey">The prompt key.</param>
    /// <param name="arguments">Template arguments, with defaults taken from prompt metadata.</param>
    /// <param name="role">The message role, or null for a system message.</param>
    /// <param name="version">The version to read, or null to let Nacos resolve it.</param>
    /// <param name="label">The label to resolve when no version is specified.</param>
    /// <param name="ct">A token that cancels the read.</param>
    /// <returns>A new message containing the rendered prompt.</returns>
    public static async Task<ChatMessage> GetChatMessageAsync(
        this INacosPromptRegistry prompts,
        string promptKey,
        IReadOnlyDictionary<string, string?>? arguments = null,
        ChatRole? role = null,
        string? version = null,
        string? label = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(prompts);
        ArgumentException.ThrowIfNullOrWhiteSpace(promptKey);
        ct.ThrowIfCancellationRequested();

        NacosPrompt prompt = await prompts.GetPromptAsync(promptKey, version, label, ct);
        ct.ThrowIfCancellationRequested();
        return prompt.ToChatMessage(arguments, role);
    }
}
