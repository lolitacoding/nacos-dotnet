using Lolitacoding.Nacos.Extensions.Configuration;
using Microsoft.Extensions.Configuration;

namespace Lolitacoding.Nacos.Tests.Configuration;

/// <summary>
/// Verifies how the Nacos configuration source is attached and validated.
/// </summary>
public sealed class NacosConfigurationExtensionsTests
{
    private const string Server = "http://127.0.0.1:8848";

    [Fact]
    public void AddNacosConfiguration_AddsASource()
    {
        var builder = new ConfigurationBuilder();

        builder.AddNacosConfiguration(options =>
        {
            options.Client.ServerAddresses = [Server];
            options.DataIds = ["app.json"];
        });

        builder.Sources.ShouldHaveSingleItem().ShouldBeOfType<NacosConfigurationSource>();
    }

    [Fact]
    public void AddNacosConfiguration_RequiresADataId()
    {
        var builder = new ConfigurationBuilder();

        Should.Throw<NacosConfigurationException>(() =>
            builder.AddNacosConfiguration(options => options.Client.ServerAddresses = [Server]));
    }

    [Fact]
    public void AddNacosConfiguration_RequiresAServerAddress()
    {
        var builder = new ConfigurationBuilder();

        Should.Throw<NacosConfigurationException>(() =>
            builder.AddNacosConfiguration(options => options.DataIds = ["app.json"]));
    }

    [Fact]
    public void AddNacosConfiguration_RejectsWhitespaceDataIds()
    {
        var builder = new ConfigurationBuilder();

        Should.Throw<NacosConfigurationException>(() =>
            builder.AddNacosConfiguration(options =>
            {
                options.Client.ServerAddresses = [Server];
                options.DataIds = ["app.json", "   "];
            }));
    }

    [Fact]
    public void AddNacosConfiguration_RequiresAGroupName()
    {
        var builder = new ConfigurationBuilder();

        Should.Throw<NacosConfigurationException>(() =>
            builder.AddNacosConfiguration(options =>
            {
                options.Client.ServerAddresses = [Server];
                options.DataIds = ["app.json"];
                options.GroupName = " ";
            }));
    }

    [Fact]
    public void AddNacosConfiguration_BindsFromASection()
    {
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Nacos:Client:ServerAddresses:0"] = Server,
                ["Nacos:Client:GrpcPortOffset"] = "1135",
                ["Nacos:Client:RequestTimeout"] = "00:00:08",
                ["Nacos:Client:AccessToken"] = "test-token",
                ["Nacos:Client:Tls:ServerCertificateAuthorityFile"] = "trusted.pem",
                ["Nacos:Client:Config:EnableLocalCache"] = "false",
                ["Nacos:GroupName"] = "CUSTOM_GROUP",
                ["Nacos:DataIds:0"] = "app.json",
                ["Nacos:DataIds:1"] = "override.json",
            })
            .Build();

        var builder = new ConfigurationBuilder();
        builder.AddNacosConfiguration(configuration.GetSection("Nacos"));

        NacosConfigurationSource source = builder.Sources.ShouldHaveSingleItem().ShouldBeOfType<NacosConfigurationSource>();
        source.Options.GroupName.ShouldBe("CUSTOM_GROUP");
        source.Options.DataIds.ShouldBe(["app.json", "override.json"]);
        source.Options.Client.ServerAddresses.ShouldBe([Server]);
        source.Options.Client.GrpcPortOffset.ShouldBe(1135);
        source.Options.Client.RequestTimeout.ShouldBe(TimeSpan.FromSeconds(8));
        source.Options.Client.AccessToken.ShouldBe("test-token");
        source.Options.Client.Tls.ServerCertificateAuthorityFile.ShouldBe("trusted.pem");
        source.Options.Client.Config.EnableLocalCache.ShouldBeFalse();
    }

    [Fact]
    public void AddNacosConfiguration_ValidatesClientOptionsAndAcceptsAnAddressServer()
    {
        var builder = new ConfigurationBuilder();
        builder.AddNacosConfiguration(source =>
        {
            source.Client.Endpoint = "addresses.example.org";
            source.DataIds = ["app.json"];
        });

        Should.Throw<NacosConfigurationException>(() => builder.AddNacosConfiguration(source =>
        {
            source.Client.ServerAddresses = [Server];
            source.Client.UserName = "test-user";
            source.Client.Password = "test-password";
            source.Client.AccessToken = "test-token";
            source.DataIds = ["app.json"];
        }));

        builder.Sources.ShouldHaveSingleItem();
    }

    [Fact]
    public void AddNacosConfiguration_ThrowsWhenTheBoundSectionIsIncomplete()
    {
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Nacos:Client:ServerAddresses:0"] = Server,
            })
            .Build();

        var builder = new ConfigurationBuilder();

        Should.Throw<NacosConfigurationException>(() =>
            builder.AddNacosConfiguration(configuration.GetSection("Nacos")));
    }
}
