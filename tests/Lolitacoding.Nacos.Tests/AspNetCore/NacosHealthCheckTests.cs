using Lolitacoding.Nacos.AspNetCore;
using Lolitacoding.Nacos.Client;
using Lolitacoding.Nacos.Config;
using Lolitacoding.Nacos.Extensions.DependencyInjection;
using Lolitacoding.Nacos.Naming;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using NSubstitute;

namespace Lolitacoding.Nacos.Tests.AspNetCore;

public sealed class NacosHealthCheckTests
{
    [Theory]
    [InlineData(NacosServerStatus.Up, NacosServerStatus.Up, HealthStatus.Healthy)]
    [InlineData(NacosServerStatus.Up, NacosServerStatus.Down, HealthStatus.Unhealthy)]
    [InlineData(NacosServerStatus.Down, NacosServerStatus.Up, HealthStatus.Unhealthy)]
    [InlineData(NacosServerStatus.Down, NacosServerStatus.Down, HealthStatus.Unhealthy)]
    public async Task Probe_ReadsOnlyTheTwoConnectionStates(
        NacosServerStatus configStatus, NacosServerStatus namingStatus, HealthStatus expected)
    {
        var config = Substitute.For<INacosConfigClient>();
        var naming = Substitute.For<INacosNamingClient>();
        config.ServerStatus.Returns(configStatus);
        naming.ServerStatus.Returns(namingStatus);
        var services = new ServiceCollection();
        services.AddSingleton(config).AddSingleton(naming);
        services.AddHealthChecks().AddNacosHealthCheck();
        await using ServiceProvider provider = services.BuildServiceProvider();

        HealthReport report = await provider.GetRequiredService<HealthCheckService>()
            .CheckHealthAsync(TestContext.Current.CancellationToken);

        HealthReportEntry entry = report.Entries["nacos"];
        entry.Status.ShouldBe(expected);
        entry.Data["config"].ShouldBe(configStatus.ToString());
        entry.Data["naming"].ShouldBe(namingStatus.ToString());
        config.ReceivedCalls().Single().GetMethodInfo().Name.ShouldBe("get_ServerStatus");
        naming.ReceivedCalls().Single().GetMethodInfo().Name.ShouldBe("get_ServerStatus");
    }

    [Fact]
    public async Task Probe_TracksDisconnectAndRecoveryWithCustomRegistration()
    {
        var config = Substitute.For<INacosConfigClient>();
        var naming = Substitute.For<INacosNamingClient>();
        config.ServerStatus.Returns(NacosServerStatus.Up);
        naming.ServerStatus.Returns(NacosServerStatus.Up, NacosServerStatus.Down, NacosServerStatus.Up);
        var services = new ServiceCollection();
        services.AddSingleton(config).AddSingleton(naming);
        services.AddHealthChecks().AddNacosHealthCheck("registry", HealthStatus.Degraded, ["ready"]);
        await using ServiceProvider provider = services.BuildServiceProvider();
        HealthCheckService checks = provider.GetRequiredService<HealthCheckService>();

        foreach (HealthStatus expected in new[] { HealthStatus.Healthy, HealthStatus.Degraded, HealthStatus.Healthy })
        {
            HealthReport report = await checks.CheckHealthAsync(
                check => check.Tags.Contains("ready"), TestContext.Current.CancellationToken);
            report.Entries["registry"].Status.ShouldBe(expected);
        }
    }

    [Fact]
    public async Task Probe_BeforeStartupUsesSharedClientsAndReportsUnhealthy()
    {
        var services = new ServiceCollection();
        services.AddHealthChecks().AddNacosHealthCheck();
        services.AddNacos(options => options.ServerAddresses = ["http://127.0.0.1:8848"]);
        await using ServiceProvider provider = services.BuildServiceProvider();
        NacosClient client = provider.GetServices<NacosClient>().Single();
        provider.GetRequiredService<INacosConfigClient>().ShouldBeSameAs(client.Config);
        provider.GetRequiredService<INacosNamingClient>().ShouldBeSameAs(client.Naming);

        HealthReport report = await provider.GetRequiredService<HealthCheckService>()
            .CheckHealthAsync(TestContext.Current.CancellationToken);

        report.Entries["nacos"].Exception.ShouldBeNull();
        report.Status.ShouldBe(HealthStatus.Unhealthy);
    }
}
