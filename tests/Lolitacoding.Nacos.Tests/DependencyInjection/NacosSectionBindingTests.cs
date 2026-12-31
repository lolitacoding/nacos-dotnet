using System.Globalization;
using System.Net.Security;
using System.Security.Authentication;
using Lolitacoding.Nacos.Auth;
using Lolitacoding.Nacos.Config;
using Lolitacoding.Nacos.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Lolitacoding.Nacos.Tests.DependencyInjection;

public sealed class NacosSectionBindingTests
{
    [Fact]
    public void Section_BindsNestedClientOptionsWithInvariantNumbersAndTimeSpans()
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        NacosOptions options;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            options = Resolve(new Dictionary<string, string?>
            {
                ["Nacos:ServerAddresses:1"] = "second:8848",
                ["Nacos:ServerAddresses:0"] = "first:8848",
                ["Nacos:GrpcPortOffset"] = "800",
                ["Nacos:Optional"] = "true",
                ["Nacos:RequestTimeout"] = "00:00:02.500",
                ["Nacos:ConnectionTimeout"] = "00:00:04",
                ["Nacos:HealthCheckInterval"] = "00:00:12",
                ["Nacos:HealthCheckTimeout"] = "00:00:01",
                ["Nacos:Reconnect:MaxAttempts"] = "4",
                ["Nacos:Reconnect:Multiplier"] = "1.5",
                ["Nacos:Reconnect:JitterFactor"] = "0.25",
                ["Nacos:Config:VerifyMd5"] = "false",
                ["Nacos:Config:DefaultContentType"] = "json",
                ["Nacos:Naming:DefaultCluster"] = "blue",
                ["Nacos:Naming:PushEmptyProtection"] = "true",
                ["Nacos:Naming:RedoDelay"] = "00:00:07",
                ["Nacos:AI:TransportMode"] = "http",
                ["Nacos:AI:AgentWatchTransport"] = "Polling",
                ["Nacos:AI:McpTransportMode"] = "Grpc",
                ["Nacos:AI:PromptTransportMode"] = "Auto",
                ["Nacos:AI:AgentTransportMode"] = "",
            });
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }

        options.ServerAddresses.ShouldBe(["first:8848", "second:8848"]);
        options.GrpcPortOffset.ShouldBe(800);
        options.Optional.ShouldBeTrue();
        options.RequestTimeout.ShouldBe(TimeSpan.FromMilliseconds(2500));
        options.ConnectionTimeout.ShouldBe(TimeSpan.FromSeconds(4));
        options.HealthCheckInterval.ShouldBe(TimeSpan.FromSeconds(12));
        options.HealthCheckTimeout.ShouldBe(TimeSpan.FromSeconds(1));
        options.Reconnect.MaxAttempts.ShouldBe(4);
        options.Reconnect.Multiplier.ShouldBe(1.5);
        options.Reconnect.JitterFactor.ShouldBe(0.25);
        options.Config.VerifyMd5.ShouldBeFalse();
        options.Config.DefaultContentType.ShouldBe("json");
        options.Naming.DefaultCluster.ShouldBe("blue");
        options.Naming.PushEmptyProtection.ShouldBeTrue();
        options.Naming.RedoDelay.ShouldBe(TimeSpan.FromSeconds(7));
        options.AI.TransportMode.ShouldBe(NacosAITransportMode.Http);
        options.AI.AgentWatchTransport.ShouldBe(NacosAgentWatchTransport.Polling);
        options.AI.McpTransportMode.ShouldBe(NacosAITransportMode.Grpc);
        options.AI.PromptTransportMode.ShouldBe(NacosAITransportMode.Auto);
        options.AI.AgentTransportMode.ShouldBeNull();
    }

    [Fact]
    public void Section_BindsAddressDiscoveryOidcAndTlsPreservingTheImplicitNamespace()
    {
        NacosOptions options = Resolve(new Dictionary<string, string?>
        {
            ["Nacos:Endpoint"] = "addresses.example.org",
            ["Nacos:EndpointPort"] = "8001",
            ["Nacos:EndpointContextPath"] = "/custom",
            ["Nacos:EndpointServerListName"] = "/nodes",
            ["Nacos:EndpointQueryParams"] = "?zone=blue",
            ["Nacos:EndpointRefreshInterval"] = "00:01:00",
            ["Nacos:Oidc:ClientId"] = "app",
            ["Nacos:Oidc:ClientSecret"] = "test-secret",
            ["Nacos:Oidc:TokenEndpoint"] = "https://id.example.org/token",
            ["Nacos:Tls:ClientCertificateFile"] = "client.pem",
            ["Nacos:Tls:ClientCertificateKeyFile"] = "client.key",
            ["Nacos:Tls:EnabledSslProtocols"] = "Tls12, Tls13",
            ["Nacos:Tls:CipherSuites:0"] = "TLS_AES_256_GCM_SHA384",
            ["Nacos:Tls:CipherSuites:1"] = "TLS_AES_128_GCM_SHA256",
        });

        options.NamespaceWasConfigured.ShouldBeFalse();
        options.Endpoint.ShouldBe("addresses.example.org");
        options.EndpointPort.ShouldBe(8001);
        options.EndpointContextPath.ShouldBe("/custom");
        options.EndpointServerListName.ShouldBe("nodes");
        options.EndpointQueryParams.ShouldBe("zone=blue");
        options.EndpointRefreshInterval.ShouldBe(TimeSpan.FromMinutes(1));
        NacosOidcOptions oidc = options.Oidc.ShouldNotBeNull();
        oidc.ClientId.ShouldBe("app");
        oidc.ClientSecret.ShouldBe("test-secret");
        oidc.TokenEndpoint.ShouldBe("https://id.example.org/token");
        oidc.Scope.ShouldBe("openid");
        options.Ram.ShouldBeNull();
        options.Tls.ClientCertificateFile.ShouldBe("client.pem");
        options.Tls.ClientCertificateKeyFile.ShouldBe("client.key");
        options.Tls.EnabledSslProtocols.ShouldBe(SslProtocols.Tls12 | SslProtocols.Tls13);
        options.Tls.CipherSuites.ShouldBe([TlsCipherSuite.TLS_AES_256_GCM_SHA384, TlsCipherSuite.TLS_AES_128_GCM_SHA256]);
    }

    [Fact]
    public void Section_ExtendsDelegateOptionsWithoutResettingOtherSettings()
    {
        NacosOptions options = Resolve(new Dictionary<string, string?>
        {
            ["Nacos:ServerAddresses:0"] = "second:8848",
            ["Nacos:Ram:SecretKey"] = "test-secret",
            ["Nacos:Ram:SignatureRegionId"] = "test-region",
            ["Nacos:AI:McpTransportMode"] = "",
        }, client =>
        {
            client.ServerAddresses = ["first:8848"];
            client.Ram = new NacosRamOptions { AccessKey = "test-access" };
            client.AI.McpTransportMode = NacosAITransportMode.Http;
            client.Naming.Ephemeral = false;
        });

        options.ServerAddresses.ShouldBe(["first:8848", "second:8848"]);
        NacosRamOptions ram = options.Ram.ShouldNotBeNull();
        ram.AccessKey.ShouldBe("test-access");
        ram.SecretKey.ShouldBe("test-secret");
        ram.SignatureRegionId.ShouldBe("test-region");
        options.Oidc.ShouldBeNull();
        options.AI.McpTransportMode.ShouldBeNull();
        options.Naming.Ephemeral.ShouldBeFalse();
    }

    [Fact]
    public void Section_LeavesRuntimeProvidersToTheDelegate()
    {
        using INacosAuthProvider auth = Substitute.For<INacosAuthProvider>();
        INacosConfigEncryptionProvider encryption = Substitute.For<INacosConfigEncryptionProvider>();
        encryption.AlgorithmName.Returns("test");
        NacosOptions options = Resolve(new Dictionary<string, string?>
        {
            ["Nacos:ServerAddresses:0"] = "localhost:8848",
            ["Nacos:AuthProvider:Type"] = "ignored",
            ["Nacos:Config:EncryptionProviders:0:AlgorithmName"] = "ignored",
        }, client =>
        {
            client.AuthProvider = auth;
            client.Config.EncryptionProviders.Add(encryption);
        });

        options.AuthProvider.ShouldBeSameAs(auth);
        options.Config.EncryptionProviders.ShouldHaveSingleItem().ShouldBeSameAs(encryption);
    }

    [Theory]
    [InlineData("Nacos:GrpcPortOffset", "2147483648")]
    [InlineData("Nacos:Optional", "maybe")]
    [InlineData("Nacos:ConnectionTimeout", "invalid-duration")]
    [InlineData("Nacos:Reconnect:Multiplier", "1,5")]
    [InlineData("Nacos:Reconnect:JitterFactor", "NaN")]
    [InlineData("Nacos:AI:PromptTransportMode", "999")]
    [InlineData("Nacos:AI:TransportMode", "Grpc,Http")]
    [InlineData("Nacos:Tls:EnabledSslProtocols", "999")]
    [InlineData("Nacos:Tls:CipherSuites:0", "unknown-cipher")]
    public void Section_ConversionErrorsIdentifyTheKey(string key, string value)
    {
        NacosConfigurationException error = Should.Throw<NacosConfigurationException>(() =>
            Resolve(new Dictionary<string, string?> { [key] = value }));

        error.Message.ShouldContain(key);
        error.Message.ShouldNotContain(value);
    }

    private static NacosOptions Resolve(Dictionary<string, string?> settings, Action<NacosOptions>? configure = null)
    {
        using var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(settings);
        var services = new ServiceCollection();
        if (configure is not null)
        {
            services.AddNacos(configure);
        }

        services.AddNacos(configuration.GetSection("Nacos"));
        using ServiceProvider provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<NacosOptions>>().Value;
    }
}
