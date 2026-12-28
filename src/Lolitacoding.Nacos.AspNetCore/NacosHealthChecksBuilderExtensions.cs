using Lolitacoding.Nacos.Config;
using Lolitacoding.Nacos.Extensions.DependencyInjection;
using Lolitacoding.Nacos.Naming;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Lolitacoding.Nacos.AspNetCore;

/// <summary>Registers Nacos connection readiness checks.</summary>
public static class NacosHealthChecksBuilderExtensions
{
    /// <summary>
    /// Reports healthy when both the shared configuration and naming clients are connected.
    /// </summary>
    /// <remarks>
    /// Configure the shared clients with <c>AddNacos</c>. Each probe reads local connection state
    /// without sending requests or opening the on-demand lock and AI connections.
    /// </remarks>
    /// <param name="builder">The health checks builder.</param>
    /// <param name="name">The unique name of the check.</param>
    /// <param name="failureStatus">The status when a connection is down. Defaults to <see cref="HealthStatus.Unhealthy"/>.</param>
    /// <param name="tags">Optional tags used to select this check for a health endpoint.</param>
    /// <returns>The same builder for chaining.</returns>
    public static IHealthChecksBuilder AddNacosHealthCheck(
        this IHealthChecksBuilder builder,
        string name = "nacos",
        HealthStatus? failureStatus = null,
        IEnumerable<string>? tags = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        builder.Services.AddNacos();
        return builder.AddCheck<NacosHealthCheck>(name, failureStatus, tags ?? []);
    }

    private sealed class NacosHealthCheck(INacosConfigClient config, INacosNamingClient naming) : IHealthCheck
    {
        public Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            NacosServerStatus configStatus = config.ServerStatus;
            NacosServerStatus namingStatus = naming.ServerStatus;
            var data = new Dictionary<string, object>
            {
                ["config"] = configStatus.ToString(),
                ["naming"] = namingStatus.ToString(),
            };

            bool connected = configStatus == NacosServerStatus.Up && namingStatus == NacosServerStatus.Up;
            return Task.FromResult(connected
                ? HealthCheckResult.Healthy(data: data)
                : new HealthCheckResult(context.Registration.FailureStatus,
                    $"Nacos connections: Config={configStatus}, Naming={namingStatus}.", data: data));
        }
    }
}
