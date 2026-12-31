using Lolitacoding.Nacos;
using Lolitacoding.Nacos.Client;
using Lolitacoding.Nacos.Config;
using Lolitacoding.Nacos.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

// dotnet publish samples/Sample.Aot -c Release -r win-x64
// Both entry points work with Native AOT. The server is optional for this sample.

string address = args.Length > 0 ? args[0] : "http://127.0.0.1:8848";

var options = new NacosOptions
{
    ServerAddresses = [address],
    Namespace = NacosConstants.DefaultNamespace,
    AppName = "sample-aot",
    // Tolerate an unavailable server so the sample can be run without Nacos.
    Optional = true,
};

await using (NacosClient client = NacosClient.Create(options))
{
    await client.ConnectModulesAsync(NacosModules.Config);
    Console.WriteLine($"Direct Config connection: {client.Config.ServerStatus}");
    if (client.Config.ServerStatus == NacosServerStatus.Up)
    {
        NacosConfigResult result = await client.Config.GetConfigAsync(
            new NacosConfigKey("sample.json", NacosConstants.DefaultGroup));
        Console.WriteLine(result.Exists ? $"Read '{result.Key}': {result.Content}" : $"'{result.Key}' is unavailable.");
    }
}

// The delegate and the section configure the same client. Resolving it exercises both paths.
using var configuration = new ConfigurationManager
{
    ["Nacos:ServerAddresses:0"] = address,
    ["Nacos:AI:TransportMode"] = "Http",
    ["Nacos:ConnectionTimeout"] = "00:00:05",
};
var services = new ServiceCollection();
services.AddNacos(configuration.GetSection("Nacos"));
services.AddNacos(clientOptions =>
{
    clientOptions.AppName = "sample-aot-di";
    clientOptions.Optional = true;
});
services.AddHealthChecks().AddNacosHealthCheck(NacosModules.Config);

await using ServiceProvider provider = services.BuildServiceProvider();
await provider.GetRequiredService<NacosClient>().ConnectModulesAsync(NacosModules.Config);
HealthReport report = await provider.GetRequiredService<HealthCheckService>().CheckHealthAsync();
if (report.Entries["nacos"].Exception is { } error)
{
    throw new InvalidOperationException("The Nacos readiness check failed to execute.", error);
}

Console.WriteLine($"DI Config readiness: {report.Status}");
