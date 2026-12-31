using System.Net;
using Lolitacoding.Nacos.AspNetCore;
using Lolitacoding.Nacos.Client;
using Lolitacoding.Nacos.Extensions.DependencyInjection;
using Lolitacoding.Nacos.Extensions.ServiceDiscovery;
using Lolitacoding.Nacos.Naming;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.ServiceDiscovery;

namespace Lolitacoding.Nacos.IntegrationTests;

[Trait(NacosTraits.Category, NacosTraits.Integration)]
public sealed class HostingIntegrationTests
{
    [Fact]
    public async Task WebRegistrationAndDiscovery_UseNamingAndReplayTheBoundAddress()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using NacosContainer container = await NacosContainer.StartAsync(NacosIntegrationImages.V3Image);
        var service = new NacosServiceKey(NacosHttp.UniqueId("web-it"), NacosConstants.DefaultGroup);
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddNacos(options =>
        {
            options.ServerAddresses = [container.HttpAddress];
            options.Naming.EnableLocalCache = false;
            options.Reconnect.MaxDelay = TimeSpan.FromSeconds(3);
        });
        builder.Services.AddNacosServiceDiscovery(options => options.HealthyOnly = false);
        builder.Services.AddNacosServiceRegistration(options =>
        {
            options.ServiceName = service.ServiceName;
            options.HealthCheckPath = "/ready";
        });
        builder.Services.AddHealthChecks().AddNacosHealthCheck(NacosModules.Naming);

        await using WebApplication app = builder.Build();
        app.MapHealthChecks("/ready");
        await app.StartAsync(ct);
        var address = new Uri(app.Urls.Single());
        address.Port.ShouldBeGreaterThan(0);
        NacosClient client = app.Services.GetServices<NacosClient>().Single();
        client.Config.ServerStatus.ShouldBe(NacosServerStatus.Down);
        client.Naming.ServerStatus.ShouldBe(NacosServerStatus.Up);

        using var http = new HttpClient { BaseAddress = address };
        async Task<HttpStatusCode> ReadinessAsync()
        {
            using HttpResponseMessage response = await http.GetAsync("/ready", ct);
            return response.StatusCode;
        }

        (await ReadinessAsync()).ShouldBe(HttpStatusCode.OK);
        await using NacosClient observer = NacosClient.Create(new NacosOptions
        {
            ServerAddresses = [container.HttpAddress],
            Naming = new NacosNamingOptions { EnableLocalCache = false },
            Reconnect = new NacosReconnectOptions { MaxDelay = TimeSpan.FromSeconds(3) },
        });
        Task<NacosServiceInfo> ReadAsync() => observer.Naming.GetInstancesAsync(service, healthyOnly: false, ct: ct);
        bool Registered(NacosServiceInfo result) => !result.FromLocalCache && result.Instances.Any(instance =>
            instance.IpAddress == address.Host && instance.Port == address.Port);

        NacosServiceInfo registered = await NacosEventually.BecomesAsync(ReadAsync, Registered, ct);
        Registered(registered).ShouldBeTrue();
        registered.Instances.Single().Metadata![NacosServiceRegistrationOptions.HealthCheckPathKey].ShouldBe("/ready");
        ServiceEndpointResolver resolver = app.Services.GetRequiredService<ServiceEndpointResolver>();
        ServiceEndpointSource resolved = await resolver.GetEndpointsAsync($"http+nacos://{service.ServiceName}", ct);
        resolved.Endpoints.ShouldContain(endpoint => endpoint.EndPoint.Equals(new IPEndPoint(IPAddress.Loopback, address.Port)));

        // A Nacos restart discards ephemeral registrations. Recovery must replay the original
        // Kestrel address before a fresh registry query can return it again.
        await container.StopAsync(ct);
        HttpStatusCode down = await NacosEventually.BecomesAsync(
            ReadinessAsync, status => status == HttpStatusCode.ServiceUnavailable, ct);
        down.ShouldBe(HttpStatusCode.ServiceUnavailable);
        await container.StartAsync(ct);
        NacosServiceInfo replayed = await NacosEventually.BecomesAsync(ReadAsync, Registered, ct, TimeSpan.FromMinutes(2));
        Registered(replayed).ShouldBeTrue();
        (await ReadinessAsync()).ShouldBe(HttpStatusCode.OK);
        client.Config.ServerStatus.ShouldBe(NacosServerStatus.Down);
        observer.Config.ServerStatus.ShouldBe(NacosServerStatus.Down);

        // Query before disposing the host so closing the transport cannot mask missed deregistration.
        await app.StopAsync(ct);
        NacosServiceInfo after = await NacosEventually.BecomesAsync(
            ReadAsync, result => !result.FromLocalCache && result.Instances.Count == 0, ct);
        after.FromLocalCache.ShouldBeFalse();
        after.Instances.ShouldBeEmpty();
    }
}
