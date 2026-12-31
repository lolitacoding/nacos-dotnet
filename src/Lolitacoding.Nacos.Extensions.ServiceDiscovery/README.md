# Lolitacoding.Nacos.Extensions.ServiceDiscovery

Service discovery integration for [`Lolitacoding.Nacos`](https://www.nuget.org/packages/Lolitacoding.Nacos)
and `Microsoft.Extensions.ServiceDiscovery`. It resolves service endpoint names through the Nacos
registry before HTTP requests are sent. The adapter brings in the main package, including its
`Lolitacoding.Nacos.Extensions.DependencyInjection` namespace.

```shell
dotnet add package Lolitacoding.Nacos.Extensions.ServiceDiscovery
```

## Quick start

```csharp
using Lolitacoding.Nacos.Extensions.DependencyInjection;
using Lolitacoding.Nacos.Extensions.ServiceDiscovery;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddNacos(options =>
{
    options.ServerAddresses = ["http://127.0.0.1:8848"];
});
builder.Services.AddNacosServiceDiscovery();

builder.Services.AddHttpClient("orders", client =>
{
    client.BaseAddress = new Uri("http+nacos://order-service");
}).AddServiceDiscovery();

var app = builder.Build();

app.MapGet("/", (IHttpClientFactory factory) => factory.CreateClient("orders").GetStringAsync("/orders/1"));

await app.RunAsync();
```

A URI may combine a transport scheme with `nacos` using `+`. The leading scheme decides the
protocol of the resulting request and `nacos` selects this provider. A bare name such as
`order-service` also resolves through Nacos by default.

## Registration

`AddNacosServiceDiscovery` installs the Nacos `IServiceEndpointProviderFactory` alongside the
providers that `AddServiceDiscovery()` registers, so names this provider does not claim still
resolve the way they would without this package. Configure the main client's server address
with `AddNacos` or another options source in either registration order.

The adapter requests `NacosModules.Naming` at host startup. Web registration and explicit
`AddNacosHostedService` selections combine in one hosted service. Config, Lock and AI stay idle
until selected or used. A standalone service provider activates Naming on the first resolution.
The default connection failure policy stops startup. Set `NacosOptions.Optional` to let the host
start during an outage and recover in the background. To require a live Naming connection for
readiness, explicitly register `AddHealthChecks().AddNacosHealthCheck(NacosModules.Naming)`.

```csharp
services.AddNacosServiceDiscovery();                                     // options from configuration
services.AddNacosServiceDiscovery(options => { /* configure in code */ }); // delegate
```

## Options

`NacosServiceDiscoveryOptions` provides:

| Property | Default | Notes |
| --- | --- | --- |
| `Schemes` | `["nacos"]` | URI schemes that select the Nacos provider, including composed schemes such as `http+nacos`. |
| `ResolveAllServices` | `true` | Resolve bare names without a scheme through Nacos. Set to `false` to require an explicit scheme. |
| `GroupName` | `"DEFAULT_GROUP"` | Nacos group the resolved services belong to. |
| `Cluster` | `null` | Restrict resolution to one cluster; `null` resolves all clusters. |
| `HealthyOnly` | `true` | Return only healthy, enabled instances as endpoints. |

Resolution reuses the naming client and its in-memory and on-disk failover, so a service that was
resolved once can still resolve after a restart during a control-plane outage.

## Documentation

- [Quick start](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/quickstart.md#service-discovery-with-microsoftextensionsservicediscovery)
- [Configuration reference](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/configuration.md#nacosservicediscoveryoptions)
- [FAQ](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/faq.md)

## License

[Apache-2.0](https://github.com/lolitacoding/nacos-dotnet/blob/main/LICENSE).
