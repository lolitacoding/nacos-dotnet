using Lolitacoding.Nacos.Client;
using Lolitacoding.Nacos.Extensions.DependencyInjection;
using Lolitacoding.Nacos.Hosting;
using Lolitacoding.Nacos.Protocol.Messages;
using Lolitacoding.Nacos.Tests.Transport;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lolitacoding.Nacos.Tests.DependencyInjection;

public sealed class NacosHealthCheckTests
{
    [Theory]
    [InlineData(NacosModules.None)]
    [InlineData(NacosModules.AI)]
    [InlineData(NacosModules.Config | NacosModules.AI)]
    [InlineData((NacosModules)16)]
    public void Registration_RejectsEmptyOrUnsupportedSelections(NacosModules selection)
    {
        IHealthChecksBuilder checks = new ServiceCollection().AddHealthChecks();
        Should.Throw<ArgumentOutOfRangeException>(() => checks.AddNacosHealthCheck(selection));
    }

    [Fact]
    public async Task Probe_BeforeActivationReportsDownWithoutConnecting()
    {
        var channels = new FakeNacosChannelFactory(_ => throw new InvalidOperationException("Unexpected connection"));
        ServiceCollection services = CreateServices(channels);
        services.AddHealthChecks().AddNacosHealthCheck(NacosModules.Config | NacosModules.Lock);
        services.ShouldNotContain(d => d.ImplementationType == typeof(NacosHostedService));
        await using ServiceProvider provider = services.BuildServiceProvider();

        HealthReport report = await provider.GetRequiredService<HealthCheckService>()
            .CheckHealthAsync(TestContext.Current.CancellationToken);

        HealthReportEntry entry = report.Entries["nacos"];
        entry.Exception.ShouldBeNull();
        entry.Status.ShouldBe(HealthStatus.Unhealthy);
        entry.Data.Keys.ShouldBe(["config", "lock"], ignoreOrder: true);
        entry.Data.Values.ShouldAllBe(value => value.Equals("Down"));
        channels.RequestedAddresses.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(NacosModules.Config, "config")]
    [InlineData(NacosModules.Naming, "naming")]
    [InlineData(NacosModules.Lock, "lock")]
    public async Task Probe_ReportsOnlyTheRequiredModulesRegardlessOfStartupSelection(
        NacosModules connected, string key)
    {
        var channels = new FakeNacosChannelFactory(address =>
            new FakeNacosChannel(address, FakeServerCheck.Responding(), new FakeNacosDuplexStream()));
        ServiceCollection services = CreateServices(channels);
        services.AddNacosHostedService(connected);
        services.AddHealthChecks()
            .AddNacosHealthCheck(connected)
            .AddNacosHealthCheck(NacosModules.Config | NacosModules.Naming | NacosModules.Lock, "all");
        await using ServiceProvider provider = services.BuildServiceProvider();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await provider.GetServices<IHostedService>().OfType<NacosHostedService>().Single().StartAsync(ct);

        HealthReport report = await provider.GetRequiredService<HealthCheckService>().CheckHealthAsync(ct);

        report.Entries["nacos"].Status.ShouldBe(HealthStatus.Healthy);
        report.Entries["nacos"].Data.Single().Key.ShouldBe(key);
        report.Entries["all"].Status.ShouldBe(HealthStatus.Unhealthy);
        report.Entries["all"].Data[key].ShouldBe("Up");
        channels.RequestedAddresses.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Probe_TracksDisconnectAndRecoveryWithCustomRegistration()
    {
        var first = new FakeNacosDuplexStream();
        var next = new FakeNacosDuplexStream { AutoAckSetup = false };
        var reconnecting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int attempts = 0;
        var channels = new FakeNacosChannelFactory(address =>
        {
            if (Interlocked.Increment(ref attempts) == 1)
            {
                return new FakeNacosChannel(address, FakeServerCheck.Responding(), first);
            }

            reconnecting.TrySetResult();
            return new FakeNacosChannel(address, FakeServerCheck.Responding(), next);
        });
        ServiceCollection services = CreateServices(channels);
        services.AddHealthChecks()
            .AddNacosHealthCheck(NacosModules.Naming, "registry", HealthStatus.Degraded, ["ready"])
            .AddNacosHealthCheck(NacosModules.Config);
        await using ServiceProvider provider = services.BuildServiceProvider();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        NacosClient client = provider.GetRequiredService<NacosClient>();
        HealthCheckService checks = provider.GetRequiredService<HealthCheckService>();
        async Task<HealthStatus> ReadAsync()
        {
            HealthReport report = await checks.CheckHealthAsync(
                check => check.Tags.Contains("ready"), timeout.Token);
            report.Entries.Single().Key.ShouldBe("registry");
            return report.Status;
        }

        await client.ConnectModulesAsync(NacosModules.Naming, timeout.Token);
        (await ReadAsync()).ShouldBe(HealthStatus.Healthy);
        first.EndStream();
        await reconnecting.Task.WaitAsync(timeout.Token);
        (await ReadAsync()).ShouldBe(HealthStatus.Degraded);

        next.Push(TestPayload.ForRequest(new SetupAckRequest { AbilityTable = [] }));
        while (client.Naming.ServerStatus == NacosServerStatus.Down)
        {
            await Task.Delay(10, timeout.Token);
        }

        (await ReadAsync()).ShouldBe(HealthStatus.Healthy);
        attempts.ShouldBe(2);
    }

    private static ServiceCollection CreateServices(FakeNacosChannelFactory channels)
    {
        var options = new NacosOptions { ServerAddresses = ["127.0.0.1:8848"] };
        options.Reconnect.InitialDelay = TimeSpan.FromMilliseconds(1);
        var services = new ServiceCollection();
        services.AddSingleton(_ => new NacosClient(NacosClientFactory.Create(
            options, null, channels, TimeProvider.System, NullLoggerFactory.Instance)));
        return services;
    }
}
