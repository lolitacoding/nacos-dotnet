using Lolitacoding.Nacos.Client;
using Lolitacoding.Nacos.Config;
using Lolitacoding.Nacos.Naming;

namespace Lolitacoding.Nacos.IntegrationTests;

[Trait(NacosTraits.Category, NacosTraits.Integration)]
public sealed class ModuleIsolationIntegrationTests
{
    [Fact]
    public async Task ConcurrentReadsAndTargetedStartup_ActivateOnlyTheirOwnModules()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using NacosContainer server = await NacosContainer.StartAsync(NacosIntegrationImages.V3Image);
        var options = new NacosOptions { ServerAddresses = [server.HttpAddress] };
        await using NacosClient reader = NacosClient.Create(options);
        await using NacosClient owner = NacosClient.Create(options);
        var service = new NacosServiceKey(NacosHttp.UniqueId("lazy-naming"), NacosConstants.DefaultGroup);
        var key = new NacosConfigKey(NacosHttp.UniqueId("lazy-config"), NacosConstants.DefaultGroup);

        await Task.WhenAll(
            reader.Config.GetConfigAsync(key, ct),
            reader.ConnectModulesAsync(NacosModules.Config, ct),
            owner.Naming.RegisterInstanceAsync(service, new NacosInstance("127.0.0.1", 9001), ct));

        reader.Config.ServerStatus.ShouldBe(NacosServerStatus.Up);
        reader.Naming.ServerStatus.ShouldBe(NacosServerStatus.Down);
        owner.Config.ServerStatus.ShouldBe(NacosServerStatus.Down);
        owner.Naming.ServerStatus.ShouldBe(NacosServerStatus.Up);
        owner.GetServerStatus(NacosModules.Lock).ShouldBe(NacosServerStatus.Down);

        await reader.ConnectAsync(ct);
        reader.Config.ServerStatus.ShouldBe(NacosServerStatus.Up);
        reader.Naming.ServerStatus.ShouldBe(NacosServerStatus.Up);
        reader.GetServerStatus(NacosModules.Lock).ShouldBe(NacosServerStatus.Down);
        await owner.Naming.DeregisterInstanceAsync(service, new NacosInstance("127.0.0.1", 9001), ct);
    }
}
