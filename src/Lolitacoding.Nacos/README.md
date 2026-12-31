# Lolitacoding.Nacos

Modern **.NET 11** client SDK for [Nacos](https://nacos.io) 3.x: configuration center,
service registration and discovery, distributed locking, and the AI registry.

```shell
dotnet add package Lolitacoding.Nacos
```

The main package includes all four clients, dependency injection, optional hosted startup and
readiness checks. Each adapter below also brings in the main package.

| Package | Purpose |
| --- | --- |
| [`Lolitacoding.Nacos.Extensions.Configuration`](https://www.nuget.org/packages/Lolitacoding.Nacos.Extensions.Configuration) | `AddNacosConfiguration(...)` with hot reload and a separate Config-only bootstrap client. |
| [`Lolitacoding.Nacos.Extensions.ServiceDiscovery`](https://www.nuget.org/packages/Lolitacoding.Nacos.Extensions.ServiceDiscovery) | `AddNacosServiceDiscovery()` integration for `Microsoft.Extensions.ServiceDiscovery`. |
| [`Lolitacoding.Nacos.AspNetCore`](https://www.nuget.org/packages/Lolitacoding.Nacos.AspNetCore) | Automatic instance registration and deregistration for ASP.NET Core applications. |

Upgrading from 0.2.x? Remove the separate DI package, keep the
`Lolitacoding.Nacos.Extensions.DependencyInjection` namespace and rebuild your application.
[0.3.0 migration guide](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/migration-to-0.3.0.md)

## Quick start

Each module connects on its first operation. This example opens only the Config connection.

```csharp
using Lolitacoding.Nacos;
using Lolitacoding.Nacos.Client;
using Lolitacoding.Nacos.Config;

var options = new NacosOptions
{
    ServerAddresses = ["http://127.0.0.1:8848"],
    Namespace = NacosConstants.DefaultNamespace,   // "public"
    AppName = "my-service",
};

await using NacosClient client = NacosClient.Create(options);

var key = new NacosConfigKey("my-service.json", NacosConstants.DefaultGroup);

// Read a value. A missing configuration is not an error: check result.Exists.
NacosConfigResult result = await client.Config.GetConfigAsync(key);
Console.WriteLine(result.Exists ? result.Content : "(not set)");

// Publish a value.
await client.Config.PublishConfigAsync(
    key, """{"Logging":{"LogLevel":"Debug"}}""", contentType: "json");

// React to changes. The sequence never completes unless the cancellation token fires.
await foreach (NacosConfigChange change in client.Config.ListenAsync(key))
{
    Console.WriteLine($"{change.Key} (previous md5 {change.PreviousMd5}): {change.Content}");
}
```

To connect ahead of the first request, call `await client.ConnectModulesAsync(NacosModules.Config)`
or combine flags with `|`. The existing `await client.ConnectAsync()` connects Config and Naming.
The default gRPC port is the HTTP port plus 1000 (8848 → 9848). Open both ports when the server
is behind a firewall.

## Dependency injection and options

```csharp
using Lolitacoding.Nacos;
using Lolitacoding.Nacos.Config;
using Lolitacoding.Nacos.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;

var services = new ServiceCollection();
services.AddNacos(options => options.ServerAddresses = ["http://127.0.0.1:8848"]);

await using var provider = services.BuildServiceProvider();
var config = provider.GetRequiredService<INacosConfigClient>();
var result = await config.GetConfigAsync(new NacosConfigKey("my-service.json", NacosConstants.DefaultGroup));
Console.WriteLine(result.Content);
```

`AddNacos` registers one container-owned `NacosClient` and its `INacosConfigClient`,
`INacosNamingClient`, `INacosLockClient` and `INacosAIClient` singletons. Repeated registrations
share the same root. Registration, resolution and default host startup leave all modules idle.
The container disposes its client at shutdown. Use `await using` for a client you create directly.

Use `services.AddNacos(configuration.GetSection("Nacos"))` to read a section or
`services.AddNacos()` when configuring options separately. The section is read when DI resolves
and validates `NacosOptions`, including values added by later providers. Supply `ServerAddresses`
or an address server through `Endpoint`. Each client captures a snapshot at creation.
Both the delegate and explicit section mapping support Native AOT. Supply runtime instances
such as `AuthProvider` and `Config.EncryptionProviders` through the delegate.

## Hosted startup and readiness

In a Worker or Web application, select startup and readiness modules independently.

```csharp
builder.Services.AddNacos(builder.Configuration.GetSection("Nacos"));
builder.Services.AddNacosHostedService(NacosModules.Config | NacosModules.Naming);
builder.Services.AddHealthChecks().AddNacosHealthCheck(NacosModules.Naming);
```

This preconnects both modules and uses Naming for readiness. `AddNacosHostedService()` defaults
to `NacosModules.None`. Repeated calls combine their selections in one hosted service.
`ConnectionTimeout` defaults to ten seconds. A failed preconnection stops startup by default.
Set `Optional = true` to allow background recovery and use available local snapshots during an outage.

The check reads local state for one or more of Config, Naming and Lock. Activate required modules
before taking traffic. An idle required module reports `Down` and fails the check. AI can run over
HTTP and is excluded from this check. Use `client.GetServerStatus(NacosModules.Naming)` to read one
status directly. A Worker can report results with an `IHealthCheckPublisher`.
[Worker example](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/quickstart.md#preconnect-and-publish-readiness-in-a-worker)

## HTTP client customization

Authentication, address discovery and AI HTTP requests use the named `Lolitacoding.Nacos` client.
After `AddNacos`, configure it through `IHttpClientFactory` or attach telemetry and resilience handlers.

```csharp
builder.Services.AddHttpClient(NacosServiceCollectionExtensions.HttpClientName)
    .ConfigureHttpClient(http => http.Timeout = TimeSpan.FromSeconds(30));
```

## Service registration and discovery

```csharp
using Lolitacoding.Nacos.Naming;

var service = new NacosServiceKey("order-service", NacosConstants.DefaultGroup);

await client.Naming.RegisterInstanceAsync(
    service,
    new NacosInstance(ipAddress: "10.0.0.5", port: 8080, weight: 1.0));

NacosServiceInfo info = await client.Naming.GetInstancesAsync(service);
foreach (NacosInstance instance in info.HealthyInstances)
{
    Console.WriteLine(instance.Endpoint);
}

await foreach (NacosServiceChange change in client.Naming.SubscribeAsync(service))
{
    Console.WriteLine($"{change.Key} now has {change.Instances.Count} instance(s).");
}
```

The naming module also supports batch registration through `RegisterInstancesAsync`, client-side
instance selectors, fuzzy service watches, paged service listing and optional load-balancing helpers.

## Configuration features

- Streaming changes with `ListenAsync` or callback listeners with `AddListenerAsync`.
- Pattern watches with `WatchAsync("feature.*", ...)` to follow matching configuration membership.
- Client-side filters through `INacosConfigFilter`, including the built-in encryption filter for
  `cipher-*` data ids when an `INacosConfigEncryptionProvider` is configured.
- On-disk failover snapshots and conditional reads through `GetConfigConditionalAsync`.

## Distributed locking

```csharp
using Lolitacoding.Nacos.Locking;

NacosLock nightlyLock = client.Lock.GetLock(
    new NacosLockKey("nightly-reindex"),
    new NacosLockOptions { LeaseDuration = TimeSpan.FromSeconds(15) });

// CancellationToken belongs to the caller.
await using NacosLockLease lease = await nightlyLock.AcquireAsync(cancellationToken);

// ... the work this lock protects ...

if (!lease.IsHeld)
{
    // The lease was lost while the work ran.
}
```

The lock service was introduced in Nacos **3.3**. A 3.2 server only provides acquire and release,
so renewals and queued waiting require a 3.3 server. A lock is a lease without a fencing token;
critical sections that must not outlive the lock check `lease.IsHeld` before committing.

## AI registry

`client.AI` covers the MCP server registry, prompts, skills, agent specifications, A2A agent cards
and the RAD agent registry, including the RAD agent watch that receives server push hints. The AI
registry is served from Nacos **3.0.3** on, the agent card registry from **3.1.0** on, prompts,
skills and agent specifications from **3.2.0** on, and the RAD agent registry from **3.3** on.

```csharp
using Lolitacoding.Nacos.AI;

NacosMcpServerDetail server = await client.AI.Mcp.GetServerAsync("weather", ct: cancellationToken);
```

Reads and subscriptions are also documented in the
[quick start](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/quickstart.md#11-use-the-ai-registry).

## Observability

Traces and metrics are published under the source and meter name `Lolitacoding.Nacos`:

```csharp
using Lolitacoding.Nacos.Diagnostics;

Console.WriteLine(NacosDiagnostics.ActivitySourceName);
Console.WriteLine(NacosDiagnostics.MeterName);
```

## Documentation

- [Quick start](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/quickstart.md)
- [Configuration reference](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/configuration.md)
- [FAQ](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/faq.md)
- [Protocol notes](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/protocol-notes.md)
- [Java SDK parity](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/java-parity.md)

## License

[Apache-2.0](https://github.com/lolitacoding/nacos-dotnet/blob/main/LICENSE).
