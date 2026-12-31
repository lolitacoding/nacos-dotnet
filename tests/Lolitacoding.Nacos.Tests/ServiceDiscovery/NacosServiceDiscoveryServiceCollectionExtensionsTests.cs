using System.Net;
using Lolitacoding.Nacos.Extensions.DependencyInjection;
using Lolitacoding.Nacos.Extensions.ServiceDiscovery;
using Lolitacoding.Nacos.Hosting;
using Lolitacoding.Nacos.Naming;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.ServiceDiscovery;

namespace Lolitacoding.Nacos.Tests.ServiceDiscovery;

/// <summary>
/// Verifies the dependency injection registration of the Nacos service discovery integration.
/// </summary>
public sealed class NacosServiceDiscoveryServiceCollectionExtensionsTests
{
    private const string Server = "http://127.0.0.1:8848";

    [Fact]
    public void AddNacosServiceDiscovery_RegistersTheNacosProviderFactory()
    {
        using ServiceProvider provider = Services().BuildServiceProvider();

        provider.GetServices<IServiceEndpointProviderFactory>()
            .ShouldContain(factory => factory is NacosServiceEndpointProviderFactory);
    }

    [Theory]
    [InlineData("http+nacos://order-service")]
    [InlineData("order-service")]
    public async Task AddNacosServiceDiscovery_ResolvesNamingBeforeTheDnsFallback(string service)
    {
        ServiceCollection services = Services();
        await using var naming = new FakeNamingClient(ServiceDiscoveryTestData.Info(
            ServiceDiscoveryTestData.Instance("127.0.0.1", 8080)));
        services.AddSingleton<INacosNamingClient>(naming);
        await using ServiceProvider provider = services.BuildServiceProvider();
        provider.GetRequiredService<IOptions<NacosStartupOptions>>().Value.Modules.ShouldBe(NacosModules.Naming);

        ServiceEndpointResolver resolver = provider.GetRequiredService<ServiceEndpointResolver>();
        ServiceEndpointSource resolved = await resolver.GetEndpointsAsync(service, TestContext.Current.CancellationToken);
        resolved.Endpoints.Single().EndPoint.ShouldBe(new IPEndPoint(IPAddress.Loopback, 8080));
        naming.LastService.ShouldBe(ServiceDiscoveryTestData.Key);
    }

    [Fact]
    public void AddNacosServiceDiscovery_IsIdempotent()
    {
        ServiceCollection services = Services();
        services.AddNacosServiceDiscovery(o => { });

        using ServiceProvider provider = services.BuildServiceProvider();

        provider.GetServices<IServiceEndpointProviderFactory>()
            .Count(factory => factory is NacosServiceEndpointProviderFactory)
            .ShouldBe(1);
    }

    [Fact]
    public void AddNacosServiceDiscovery_BindsTheOptions()
    {
        using ServiceProvider provider = Services(o =>
        {
            o.GroupName = "TENANT_A";
            o.Cluster = "zone-a";
            o.HealthyOnly = false;
            o.ResolveAllServices = false;
        }).BuildServiceProvider();

        NacosServiceDiscoveryOptions options =
            provider.GetRequiredService<IOptions<NacosServiceDiscoveryOptions>>().Value;

        options.GroupName.ShouldBe("TENANT_A");
        options.Cluster.ShouldBe("zone-a");
        options.HealthyOnly.ShouldBeFalse();
        options.ResolveAllServices.ShouldBeFalse();
    }

    [Fact]
    public void AddNacosServiceDiscovery_RejectsAnEmptyGroupWhenResolved()
    {
        using ServiceProvider provider = Services(o => o.GroupName = " ").BuildServiceProvider();

        Should.Throw<OptionsValidationException>(
            () => provider.GetRequiredService<IOptions<NacosServiceDiscoveryOptions>>().Value);
    }

    private static ServiceCollection Services(Action<NacosServiceDiscoveryOptions>? configure = null)
    {
        var services = new ServiceCollection();

        // A real host always provides configuration; the configuration endpoint provider the
        // ServiceDiscovery package registers depends on it.
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());

        services.AddNacosServiceDiscovery(configure ?? (_ => { }));

        // AddNacosServiceDiscovery registers the client graph, but the server address still has to
        // come from somewhere so the shared options validate.
        services.AddNacos(o => o.ServerAddresses = [Server]);

        return services;
    }
}
