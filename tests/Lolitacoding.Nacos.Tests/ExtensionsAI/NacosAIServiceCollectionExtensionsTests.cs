using Lolitacoding.Nacos.AI;
using Lolitacoding.Nacos.Client;
using Lolitacoding.Nacos.Extensions.AI;
using Lolitacoding.Nacos.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Lolitacoding.Nacos.Tests.ExtensionsAI;

public sealed class NacosAIServiceCollectionExtensionsTests
{
    [Fact]
    public void AddNacosAI_RegistersOneFactoryAndDoesNotRequestHostedStartup()
    {
        var services = new ServiceCollection();

        services.AddNacosAI().ShouldBeSameAs(services);
        services.AddNacosAI();

        services.Count(descriptor => descriptor.ServiceType == typeof(NacosMcpClientFactory)).ShouldBe(1);
        services.Count(descriptor => descriptor.ServiceType == typeof(NacosClient)).ShouldBe(1);
        services.ShouldNotContain(descriptor => descriptor.ServiceType == typeof(IHostedService));
    }

    [Fact]
    public async Task AddNacosAI_UsesTheExistingAIRegistryWithoutReadingItWhenResolved()
    {
        var registry = Substitute.For<INacosMcpRegistry>();
        var ai = Substitute.For<INacosAIClient>();
        ai.Mcp.Returns(registry);
        var services = new ServiceCollection();
        services.AddSingleton(ai);
        services.AddNacosAI();

        await using ServiceProvider provider = services.BuildServiceProvider();
        NacosMcpClientFactory first = provider.GetRequiredService<NacosMcpClientFactory>();
        NacosMcpClientFactory second = provider.GetRequiredService<NacosMcpClientFactory>();

        first.ShouldBeSameAs(second);
        provider.GetRequiredService<INacosAIClient>().ShouldBeSameAs(ai);
        registry.ReceivedCalls().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AddNacosAI_PreservesNacosConfigurationInEitherRegistrationOrder(bool configureFirst)
    {
        var services = new ServiceCollection();
        if (configureFirst)
        {
            services.AddNacos(options => options.ServerAddresses = ["https://nacos.example:8848"]);
        }

        services.AddNacosAI();
        if (!configureFirst)
        {
            services.AddNacos(options => options.ServerAddresses = ["https://nacos.example:8848"]);
        }

        await using ServiceProvider provider = services.BuildServiceProvider();
        provider.GetRequiredService<IOptions<NacosOptions>>().Value.ServerAddresses
            .ShouldBe(["https://nacos.example:8848"]);
    }
}
