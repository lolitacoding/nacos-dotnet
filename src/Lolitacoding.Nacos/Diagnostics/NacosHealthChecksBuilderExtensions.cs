using Lolitacoding.Nacos.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Lolitacoding.Nacos.Extensions.DependencyInjection;

/// <summary>Registers readiness checks for locally observed Nacos connections.</summary>
public static class NacosHealthChecksBuilderExtensions
{
    /// <summary>Reports healthy when every required module is connected.</summary>
    /// <param name="builder">The health checks builder.</param>
    /// <param name="requiredModules">One or more of Config, Naming and Lock.</param>
    /// <param name="name">The unique name of the check.</param>
    /// <param name="failureStatus">The status when a connection is down. Defaults to <see cref="HealthStatus.Unhealthy"/>.</param>
    /// <param name="tags">Optional tags for selecting the check.</param>
    /// <returns>The same builder for chaining.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The selection is empty or contains an unsupported module.</exception>
    /// <remarks>
    /// The check reads the host client's local state. It never connects or probes a server.
    /// Activate required modules explicitly or through <see cref="NacosServiceCollectionExtensions.AddNacosHostedService"/>
    /// before taking traffic. An idle module reports Down. AI supports HTTP operations that have
    /// no persistent connection to observe.
    /// </remarks>
    public static IHealthChecksBuilder AddNacosHealthCheck(
        this IHealthChecksBuilder builder,
        NacosModules requiredModules,
        string name = "nacos",
        HealthStatus? failureStatus = null,
        IEnumerable<string>? tags = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        const NacosModules supported = NacosModules.Config | NacosModules.Naming | NacosModules.Lock;
        if (requiredModules == NacosModules.None || (requiredModules & ~supported) != 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(requiredModules), requiredModules, "Select at least one of Config, Naming and Lock.");
        }

        builder.Services.AddNacos();
        return builder.Add(new HealthCheckRegistration(
            name,
            sp => new NacosHealthCheck(sp.GetRequiredService<NacosClient>(), requiredModules),
            failureStatus,
            tags));
    }

    private sealed class NacosHealthCheck(NacosClient client, NacosModules requiredModules) : IHealthCheck
    {
        private static readonly (NacosModules Module, string Key)[] Connections =
        [
            (NacosModules.Config, "config"),
            (NacosModules.Naming, "naming"),
            (NacosModules.Lock, "lock"),
        ];

        public Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var data = new Dictionary<string, object>(StringComparer.Ordinal);
            NacosModules down = NacosModules.None;
            foreach ((NacosModules module, string key) in Connections)
            {
                if ((requiredModules & module) == 0)
                {
                    continue;
                }

                NacosServerStatus status = client.GetServerStatus(module);
                data[key] = status.ToString();
                if (status != NacosServerStatus.Up)
                {
                    down |= module;
                }
            }

            return Task.FromResult(down == NacosModules.None
                ? HealthCheckResult.Healthy(data: data)
                : new HealthCheckResult(context.Registration.FailureStatus,
                    $"Nacos connections down: {down}.", data: data));
        }
    }
}
