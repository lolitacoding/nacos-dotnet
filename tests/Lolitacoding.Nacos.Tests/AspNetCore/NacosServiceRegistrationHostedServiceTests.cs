using Lolitacoding.Nacos.AspNetCore;
using Lolitacoding.Nacos.Client;
using Lolitacoding.Nacos.Protocol;
using Lolitacoding.Nacos.Protocol.Messages;
using Lolitacoding.Nacos.Tests.Transport;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace Lolitacoding.Nacos.Tests.AspNetCore;

public sealed class NacosServiceRegistrationHostedServiceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StopAsync_RemovesTheRegistrationAfterInitialFailure(bool retryBeforeStop)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider();
        var requests = new List<InstanceRequest>();
        var channels = new FakeNacosChannelFactory(address => new FakeNacosChannel(address, payload =>
        {
            if (PayloadCodec.ReadTypeName(payload) == nameof(ServerCheckRequest))
            {
                return FakeServerCheck.Responding()(payload);
            }

            requests.Add(PayloadCodec.DecodeRequest<InstanceRequest>(payload));
            return PayloadCodec.Encode(requests.Count == 1
                ? new InstanceResponse { ResultCode = NacosResponse.FailureCode, ErrorCode = 20005 }
                : new InstanceResponse());
        }, new FakeNacosDuplexStream()));

        var options = new NacosOptions { ServerAddresses = ["127.0.0.1:8848"], Optional = true };
        await using var client = new NacosClient(NacosClientFactory.Create(
            options, null, channels, clock, NullLoggerFactory.Instance));
        await client.ConnectModulesAsync(NacosModules.Naming, ct);

        using var started = CancellationTokenSource.CreateLinkedTokenSource(ct);
        IHostApplicationLifetime lifetime = Substitute.For<IHostApplicationLifetime>();
        lifetime.ApplicationStarted.Returns(started.Token);
        using IServer server = Substitute.For<IServer>();
        server.Features.Returns(new FeatureCollection());
        var registration = new NacosServiceRegistrationOptions
        {
            ServiceName = "orders",
            Ip = "127.0.0.1",
            Port = 5173,
        };
        using var service = new NacosServiceRegistrationHostedService(
            client, Options.Create(registration), Options.Create(options), server, lifetime,
            NullLogger<NacosServiceRegistrationHostedService>.Instance);

        await service.StartAsync(ct);
        await started.CancelAsync();
        requests.ShouldHaveSingleItem().Type.ShouldBe(InstanceRequest.RegisterType);
        if (retryBeforeStop)
        {
            clock.Advance(options.Naming.RedoDelay);
            requests.Count.ShouldBe(2);
            requests[^1].Type.ShouldBe(InstanceRequest.RegisterType);
        }

        await service.StopAsync(ct);
        // The shared client is still alive. No timer may publish the instance again.
        clock.Advance(options.Naming.RedoDelay);
        requests.Count.ShouldBe(retryBeforeStop ? 3 : 2);
        requests[^1].Type.ShouldBe(InstanceRequest.DeregisterType);
        requests[^1].ServiceName.ShouldBe(registration.ServiceName);
        requests[^1].Instance.ShouldNotBeNull().Port.ShouldBe(5173);
    }
}
