using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Lolitacoding.Nacos.Extensions.Configuration;

/// <summary>
/// Configures the Nacos <see cref="Microsoft.Extensions.Configuration.IConfigurationProvider"/>.
/// </summary>
/// <remarks>
/// Each provider owns a Config-only client. It loads settings while the container is being built,
/// including settings that can configure a separate host client.
/// </remarks>
public sealed class NacosConfigurationSourceOptions
{
    /// <summary>
    /// Gets or sets the connection, authentication, TLS and configuration settings for bootstrap.
    /// </summary>
    /// <remarks>
    /// Set <see cref="NacosOptions.Optional"/> to allow the initial build to continue when
    /// a subscription fails. A failed explicit reload preserves the active subscriptions and data.
    /// </remarks>
    public NacosOptions Client { get; set; } = new();

    /// <summary>
    /// Gets or sets the group the data ids belong to.
    /// </summary>
    public string GroupName { get; set; } = NacosConstants.DefaultGroup;

    /// <summary>
    /// Gets or sets the data ids to layer, in application order.
    /// </summary>
    /// <remarks>
    /// Later data ids override earlier ones for the same key, so a shared base document can be
    /// published first and an environment-specific override published after it.
    /// </remarks>
    public IList<string> DataIds { get; set; } = [];

    /// <summary>
    /// Gets or sets the logger factory used for the provider's diagnostics.
    /// </summary>
    /// <remarks>
    /// Optional. A configuration provider has no container to resolve a logger from, so a caller
    /// that adds the source through an <see cref="Microsoft.Extensions.Configuration.IConfigurationBuilder"/>
    /// passes one here when it wants the source's warnings to be visible. The
    /// <see cref="Microsoft.Extensions.Hosting.IHostApplicationBuilder"/> overload of
    /// <c>AddNacosConfiguration</c> fills it with a factory that is bound to the host's own at
    /// startup, and an explicitly assigned factory always wins over that.
    /// </remarks>
    public ILoggerFactory? LoggerFactory { get; set; }

    /// <summary>
    /// Validates the source configuration.
    /// </summary>
    /// <exception cref="NacosConfigurationException">A setting is missing or invalid.</exception>
    internal void Validate()
    {
        ValidateSource();

        // Direct construction and DI use the same client validation rules.
        ValidateOptionsResult result = new NacosOptionsValidator().Validate(name: null, Client);
        if (result.Failed)
        {
            throw new NacosConfigurationException(string.Join(" ", result.Failures ?? []));
        }
    }

    internal void ValidateSource()
    {
        if (Client is null)
        {
            throw new NacosConfigurationException("NacosConfigurationSourceOptions.Client is required.");
        }

        if (DataIds is null || DataIds.Count == 0)
        {
            throw new NacosConfigurationException(
                "At least one data id must be configured on NacosConfigurationSourceOptions.DataIds.");
        }

        foreach (string dataId in DataIds)
        {
            if (string.IsNullOrWhiteSpace(dataId))
            {
                throw new NacosConfigurationException(
                    "NacosConfigurationSourceOptions.DataIds contains an empty entry.");
            }
        }

        if (string.IsNullOrWhiteSpace(GroupName))
        {
            throw new NacosConfigurationException(
                "NacosConfigurationSourceOptions.GroupName cannot be empty.");
        }
    }
}
