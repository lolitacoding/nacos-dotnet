# Lolitacoding.Nacos.AspNetCore

Publish an ASP.NET Core application's listening address to Nacos and remove it during graceful
shutdown. Installing this adapter also installs the main [`Lolitacoding.Nacos`](https://www.nuget.org/packages/Lolitacoding.Nacos)
package, which provides client registration, startup connections and health checks.

```shell
dotnet add package Lolitacoding.Nacos.AspNetCore
```

## Quick start

```csharp
using Lolitacoding.Nacos;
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
    // options.HealthCheckPath = "/ready";
});

builder.Services.AddHealthChecks().AddNacosHealthCheck(NacosModules.Naming);

var app = builder.Build();

app.MapHealthChecks("/ready");

await app.RunAsync();
```

## Connection readiness

The example explicitly requires Naming for readiness. The main package's `AddNacosHealthCheck`
reads the host client's local state without opening a connection or sending a request. The default
check name is `nacos`. Its `naming` data field is `Up` or `Down`. With default settings, `/ready`
returns HTTP 200 while Naming is connected and HTTP 503 during a disconnect. The next probe
reflects a reconnect.

Combine Config, Naming and Lock flags with `|` to select the connections your application requires.
Activate each selected module before taking traffic, for example with `AddNacosHostedService`.
Use the optional `name`, `failureStatus` and `tags` parameters for existing health endpoints.
`HealthCheckPath` only publishes the path in instance metadata. You can omit the check when
the application can serve traffic from cached data during a Nacos outage.

## Lifecycle

- `AddNacosServiceRegistration` requests Naming at host startup. The discovery adapter and
  any explicit startup selections share one hosted service and client. Other modules stay idle
  until selected or used. The default connection failure policy stops startup. Set
  `NacosOptions.Optional` to tolerate initial unavailability and allow background recovery.
- The instance is registered when the server signals `ApplicationStarted`, once its bound
  addresses are known. The registration runs asynchronously and logs failures. Naming retains
  a failed registration request and retries it in the background or on reconnect.
- The advertised IP and port are inferred from the server's bound addresses. When the server binds
  a wildcard address, the first non-loopback interface address is used. Set `Ip` and `Port`
  explicitly when running behind a container port mapping or a reverse proxy.
- By default the instance is ephemeral. Nacos removes it when its connection is lost. The
  Naming client replays a successful registration after reconnect. Set `Ephemeral = false`
  to publish a persistent instance that requires explicit deregistration.
- Graceful shutdown waits for the first registration attempt and deregisters the instance by
  default (`DeregisterOnStop = true`), including when a retry published it. This also cancels
  pending registration retries. The container disposes the shared client afterward.

`AddNacosServiceRegistration` ensures the Nacos client graph is registered, so it can be called in
either order with `AddNacos`. Configure `NacosOptions` through `AddNacos(...)` or another options
source before the host starts.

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
