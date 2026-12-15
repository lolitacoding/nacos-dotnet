# Lolitacoding.Nacos.AspNetCore

Automatic Nacos service registration and deregistration for ASP.NET Core applications, built on
[`Lolitacoding.Nacos`](https://www.nuget.org/packages/Lolitacoding.Nacos) and
[`Lolitacoding.Nacos.Extensions.DependencyInjection`](https://www.nuget.org/packages/Lolitacoding.Nacos.Extensions.DependencyInjection).

```shell
dotnet add package Lolitacoding.Nacos.AspNetCore
```

## Quick start

```csharp
using Lolitacoding.Nacos.AspNetCore;
using Lolitacoding.Nacos.Extensions.DependencyInjection;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddNacos(options =>
{
    options.ServerAddresses = ["http://127.0.0.1:8848"];
    options.Namespace = "public";
});

builder.Services.AddNacosServiceRegistration(options =>
{
    options.ServiceName = "my-api";
    options.GroupName = "DEFAULT_GROUP";
    // Ip and Port are inferred from the bound server addresses; override for mapped addresses.
    // options.Ip = "10.0.0.5";
    // options.Port = 8080;
    // options.HealthCheckPath = "/health";
});

var app = builder.Build();

app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));

await app.RunAsync();
```

## Lifecycle

Registration is driven by a hosted service rather than by middleware, so the instance exists
before the server accepts traffic and is removed during graceful shutdown:

- The instance is registered when the server signals `ApplicationStarted`, once its bound
  addresses are known.
- The advertised IP and port are inferred from the server's bound addresses. When the server binds
  a wildcard address, the first non-loopback interface address is used. Set `Ip` and `Port`
  explicitly when running behind a container port mapping or a reverse proxy.
- By default the instance is ephemeral and is deregistered during graceful shutdown
  (`DeregisterOnStop = true`). The server also removes an ephemeral instance if its connection is
  lost; set `Ephemeral = false` for a persistent instance that must be deregistered explicitly.

`AddNacosServiceRegistration` ensures the Nacos client graph is registered, so it can be called in
either order with `AddNacos`. Configure `NacosOptions` through `AddNacos(...)` or another options
source before the host starts.

There are two overloads:

```csharp
services.AddNacosServiceRegistration();                                     // options from DI/configuration
services.AddNacosServiceRegistration(options => { /* configure in code */ }); // delegate
```

## Options

`NacosServiceRegistrationOptions` provides:

| Property | Default | Notes |
| --- | --- | --- |
| `ServiceName` | entry assembly name | Name to register under. |
| `GroupName` | `"DEFAULT_GROUP"` | Group the service is registered in. |
| `ClusterName` | `null` | Cluster the instance is registered in. |
| `Ip` | inferred | IP address to advertise. |
| `Port` | inferred | Port to advertise. |
| `Weight` | `1.0` | Load-balancing weight of the instance. |
| `Ephemeral` | `true` | Whether the server removes the instance when its connection is lost. |
| `DeregisterOnStop` | `true` | Deregister the instance during graceful shutdown. |
| `HealthCheckPath` | `null` | Health-check path published under the `health.check.path` metadata key. |
| `Metadata` | empty | Additional instance metadata for routing hints such as version or zone. |

## Documentation

- [Quick start](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/quickstart.md#7-automatic-registration-in-aspnet-core)
- [Configuration reference](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/configuration.md#nacosserviceregistrationoptions)
- [FAQ](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/faq.md)

## License

[Apache-2.0](https://github.com/lolitacoding/nacos-dotnet/blob/main/LICENSE).
