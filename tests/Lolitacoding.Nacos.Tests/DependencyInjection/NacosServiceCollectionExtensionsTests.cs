using System.Net;
using Lolitacoding.Nacos.AI;
using Lolitacoding.Nacos.AspNetCore;
using Lolitacoding.Nacos.Client;
using Lolitacoding.Nacos.Config;
using Lolitacoding.Nacos.Extensions.DependencyInjection;
using Lolitacoding.Nacos.Extensions.ServiceDiscovery;
using Lolitacoding.Nacos.Hosting;
using Lolitacoding.Nacos.Locking;
using Lolitacoding.Nacos.Naming;
using Lolitacoding.Nacos.Protocol.Messages;
using Lolitacoding.Nacos.Tests.AI;
using Lolitacoding.Nacos.Tests.Transport;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Lolitacoding.Nacos.Tests.DependencyInjection;

/// <summary>
/// Verifies the dependency injection registration.
/// </summary>
public sealed class NacosServiceCollectionExtensionsTests
{
    private const string Server = "http://127.0.0.1:8848";

    [Fact]
    public void AddNacos_RegistersTheSharedClientAndEveryFeatureClient()
    {
        // Disposal is synchronous on purpose: every feature client supports it, so the container's
        // default `using IHost` shutdown does not throw once the feature clients have been resolved.
        using ServiceProvider provider = Build(o => o.ServerAddresses = [Server]);

        NacosClient client = provider.GetRequiredService<NacosClient>();

        // The feature clients must be the ones the shared client exposes, not separate instances
        // with their own connections.
        provider.GetRequiredService<INacosConfigClient>().ShouldBeSameAs(client.Config);
        provider.GetRequiredService<INacosNamingClient>().ShouldBeSameAs(client.Naming);
        provider.GetRequiredService<INacosLockClient>().ShouldBeSameAs(client.Lock);
        provider.GetRequiredService<INacosAIClient>().ShouldBeSameAs(client.AI);
        provider.GetRequiredService<TimeProvider>().ShouldBe(TimeProvider.System);
    }

    [Fact]
    public void AddNacos_RegistersTheCoreOptionsValidator()
    {
        using ServiceProvider provider = Build(o => o.ServerAddresses = [Server]);

        provider.GetRequiredService<IValidateOptions<NacosOptions>>()
            .ShouldBeOfType<NacosOptionsValidator>();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AddNacos_DefaultStartupLeavesModulesAndAddressDiscoveryIdle(bool emptySelection)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        HostApplicationBuilder builder = Host.CreateApplicationBuilder();
        builder.Services.AddNacos(o => o.Endpoint = "address-server");
        using var addressServer = new AIHttpTestServer((_, _) => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        builder.Services.AddHttpClient(NacosServiceCollectionExtensions.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => addressServer);
        if (emptySelection)
        {
            builder.Services.AddNacosHostedService();
        }

        using IHost host = builder.Build();
        await host.StartAsync(ct);
        host.Services.GetServices<IHostedService>().ShouldNotContain(service => service is NacosHostedService);
        host.Services.GetService<HealthCheckService>().ShouldBeNull();
        host.Services.GetRequiredService<INacosConfigClient>().ServerStatus.ShouldBe(NacosServerStatus.Down);
        host.Services.GetRequiredService<INacosNamingClient>().ServerStatus.ShouldBe(NacosServerStatus.Down);
        host.Services.GetRequiredService<INacosLockClient>().ShouldNotBeNull();
        host.Services.GetRequiredService<INacosAIClient>().ShouldNotBeNull();
        await host.StopAsync(ct);
        addressServer.RequestCount.ShouldBe(0);
    }

    [Fact]
    public void AddNacosHostedService_CombinesAdapterAndApplicationSelections()
    {
        var services = new ServiceCollection();
        services.AddNacosServiceDiscovery();
        services.AddNacos(o => o.ServerAddresses = [Server]);
        services.AddNacosHostedService(NacosModules.Config);
        services.AddNacosServiceRegistration();
        services.AddNacosHostedService(NacosModules.Config | NacosModules.Lock);
        services.AddNacosServiceRegistration();
        services.AddNacosServiceDiscovery();

        using ServiceProvider provider = services.BuildServiceProvider();
        services.Count(d => d.ImplementationType == typeof(NacosHostedService)).ShouldBe(1);
        services.Count(d => d.ImplementationType == typeof(NacosServiceRegistrationHostedService)).ShouldBe(1);
        provider.GetServices<NacosClient>().Count().ShouldBe(1);
        provider.GetRequiredService<IOptions<NacosStartupOptions>>().Value.Modules
            .ShouldBe(NacosModules.Config | NacosModules.Naming | NacosModules.Lock);
        provider.GetService<HealthCheckService>().ShouldBeNull();
    }

    [Fact]
    public void AddNacosHostedService_RejectsUnknownFlags()
    {
        var services = new ServiceCollection();
        Should.Throw<ArgumentOutOfRangeException>(() => services.AddNacosHostedService((NacosModules)16));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AddNacosHostedService_HonoursTheConnectionFailurePolicy(bool optional)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var channels = new FakeNacosChannelFactory(address => new FakeNacosChannel(
            address, _ => throw new NacosConnectionException("refused"), new FakeNacosDuplexStream()));
        var options = new NacosOptions { ServerAddresses = [Server], Optional = optional };
        var services = new ServiceCollection();
        services.AddSingleton(_ => new NacosClient(NacosClientFactory.Create(
            options, null, channels, TimeProvider.System, NullLoggerFactory.Instance)));
        services.AddNacosHostedService(NacosModules.Naming);
        await using ServiceProvider provider = services.BuildServiceProvider();
        IHostedService startup = provider.GetRequiredService<IHostedService>();

        if (optional)
        {
            await startup.StartAsync(ct);
        }
        else
        {
            await Should.ThrowAsync<NacosConnectionException>(() => startup.StartAsync(ct));
        }

        provider.GetRequiredService<NacosClient>().Naming.ServerStatus.ShouldBe(NacosServerStatus.Down);
        channels.RequestedAddresses.Count.ShouldBe(1);
    }

    [Fact]
    public async Task AddNacosHostedService_CancellationOnlyEndsTheStartupWait()
    {
        var stream = new FakeNacosDuplexStream { AutoAckSetup = false };
        var channels = new FakeNacosChannelFactory(address =>
            new FakeNacosChannel(address, FakeServerCheck.Responding(), stream));
        var services = new ServiceCollection();
        services.AddSingleton(_ => new NacosClient(NacosClientFactory.Create(
            new NacosOptions { ServerAddresses = [Server] }, null, channels, TimeProvider.System, NullLoggerFactory.Instance)));
        services.AddNacosHostedService(NacosModules.Config);
        await using ServiceProvider provider = services.BuildServiceProvider();
        using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Task startup = provider.GetRequiredService<IHostedService>().StartAsync(cancelled.Token);
        await cancelled.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => startup);

        stream.Push(TestPayload.ForRequest(new SetupAckRequest { AbilityTable = [] }));
        await provider.GetRequiredService<NacosClient>()
            .ConnectModulesAsync(NacosModules.Config, TestContext.Current.CancellationToken);
        channels.RequestedAddresses.Count.ShouldBe(1);
    }

    [Fact]
    public void AddNacos_RejectsOptionsWithoutAServerWhenResolved()
    {
        using ServiceProvider provider = Build(o => o.Namespace = "public");

        Should.Throw<OptionsValidationException>(
            () => provider.GetRequiredService<IOptions<NacosOptions>>().Value);
    }

    [Fact]
    public void AddNacos_IsIdempotent()
    {
        var services = new ServiceCollection();
        services.AddNacos(o => o.ServerAddresses = [Server]);
        services.AddNacos(o => o.ServerAddresses = ["http://127.0.0.1:8849"]);

        using ServiceProvider provider = services.BuildServiceProvider();

        // Both calls must resolve to the same singleton, so the second cannot open a second
        // connection to a different server.
        provider.GetRequiredService<NacosClient>()
            .ShouldBeSameAs(provider.GetRequiredService<NacosClient>());
    }

    [Fact]
    public void AddNacos_ReadsTheSectionAtOptionsResolution()
    {
        using var configuration = new ConfigurationManager();
        using ServiceProvider provider = Build(section: configuration.GetSection("Nacos"));

        configuration["Nacos:ServerAddresses:0"] = Server;
        configuration["Nacos:Namespace"] = "tenant-a";

        NacosOptions options = provider.GetRequiredService<IOptions<NacosOptions>>().Value;

        options.ServerAddresses.ShouldContain(Server);
        options.Namespace.ShouldBe("tenant-a");
    }

    [Fact]
    public void HttpClientName_HasTheDocumentedValue()
    {
        NacosServiceCollectionExtensions.HttpClientName.ShouldBe("Lolitacoding.Nacos");
    }

    [Fact]
    public async Task AddNacosHostedService_HttpOnlyAiKeepsTheNamedHandlerAndOtherModulesIdle()
    {
        byte[] archive = AIHttpTestServer.CreateArchive(("hello/SKILL.md", "# Hello"));
        using var http = new AIHttpTestServer((_, _) => AIHttpTestServer.Zip(archive));
        var services = new ServiceCollection();
        services.AddNacos(options =>
        {
            options.ServerAddresses = [Server];
            options.AI.TransportMode = NacosAITransportMode.Http;
            options.AI.EnableLocalCache = false;
        });
        services.AddHttpClient(NacosServiceCollectionExtensions.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => http);
        services.AddNacosHostedService(NacosModules.AI);
        await using ServiceProvider provider = services.BuildServiceProvider();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await provider.GetRequiredService<IHostedService>().StartAsync(ct);
        http.RequestCount.ShouldBe(0);
        NacosClient client = provider.GetRequiredService<NacosClient>();
        NacosSkill skill = await client.AI.Skill.GetSkillAsync("hello", ct: ct);

        skill.Name.ShouldBe("hello");
        http.RequestCount.ShouldBe(1);
        client.Config.ServerStatus.ShouldBe(NacosServerStatus.Down);
        client.Naming.ServerStatus.ShouldBe(NacosServerStatus.Down);
    }

    private static ServiceProvider Build(
        Action<NacosOptions>? configure = null,
        IConfigurationSection? section = null)
    {
        var services = new ServiceCollection();

        if (section is not null)
        {
            services.AddNacos(section);
        }
        else
        {
            services.AddNacos(configure ?? (_ => { }));
        }

        return services.BuildServiceProvider();
    }
}
