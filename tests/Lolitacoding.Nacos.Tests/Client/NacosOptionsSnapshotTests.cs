using System.Net.Security;
using Lolitacoding.Nacos.Auth;
using Lolitacoding.Nacos.Client;
using Lolitacoding.Nacos.Config;
using Lolitacoding.Nacos.Protocol;
using Lolitacoding.Nacos.Protocol.Messages;
using Lolitacoding.Nacos.Tests.Transport;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Lolitacoding.Nacos.Tests.Client;

public sealed class NacosOptionsSnapshotTests
{
    [Fact]
    public async Task FirstHandshake_UsesSettingsFromClientCreation()
    {
        var stream = new FakeNacosDuplexStream();
        var channels = new FakeNacosChannelFactory(address =>
            new FakeNacosChannel(address, FakeServerCheck.Responding(), stream));
        var options = new NacosOptions
        {
            ServerAddresses = ["127.0.0.1:8848"],
            Namespace = "first",
        };

        await using var client = new NacosClient(NacosClientFactory.Create(
            options, null, channels, TimeProvider.System, NullLoggerFactory.Instance));
        options.Namespace = "replacement";
        options.AI.TransportMode = NacosAITransportMode.Http;

        await client.ConnectModulesAsync(NacosModules.AI, TestContext.Current.CancellationToken);
        ConnectionSetupRequest setup = PayloadCodec.Decode<ConnectionSetupRequest>(stream.Written[0])!;
        setup.Tenant.ShouldBe("first");
        setup.Labels![ProtocolHeaders.NamespaceId].ShouldBe("first");
    }

    [Fact]
    public void Snapshot_IsolatesMutableSettingsAndKeepsExternalProviders()
    {
        using INacosAuthProvider auth = Substitute.For<INacosAuthProvider>();
        INacosConfigEncryptionProvider encryption = Substitute.For<INacosConfigEncryptionProvider>();
        var options = new NacosOptions
        {
            ServerAddresses = ["127.0.0.1:8848"],
            AuthProvider = auth,
        };
        options.Config.EncryptionProviders.Add(encryption);
        options.Tls.CipherSuites.Add(TlsCipherSuite.TLS_AES_256_GCM_SHA384);

        NacosOptions active = options.Snapshot();
        options.ServerAddresses.Clear();
        options.AuthProvider = null;
        options.Config.EncryptionProviders.Clear();
        options.Tls.CipherSuites.Clear();

        active.ServerAddresses.ShouldBe(["127.0.0.1:8848"]);
        active.NamespaceWasConfigured.ShouldBeFalse();
        active.AuthProvider.ShouldBeSameAs(auth);
        active.Config.EncryptionProviders.ShouldHaveSingleItem().ShouldBeSameAs(encryption);
        active.Tls.CipherSuites.ShouldHaveSingleItem().ShouldBe(TlsCipherSuite.TLS_AES_256_GCM_SHA384);
        active.Naming.ShouldNotBeSameAs(options.Naming);
        active.Reconnect.ShouldNotBeSameAs(options.Reconnect);
        active.Config.ShouldNotBeSameAs(options.Config);
        active.AI.ShouldNotBeSameAs(options.AI);
        active.Tls.ShouldNotBeSameAs(options.Tls);
    }
}
