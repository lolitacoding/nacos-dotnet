# Lolitacoding.Nacos

Modern **.NET 11** client SDK for [Nacos](https://nacos.io) 3.x: configuration center,
service registration and discovery, distributed locking, and the AI registry.

```shell
dotnet add package Lolitacoding.Nacos
```

This is the core package and contains the protocol, transport and the configuration, naming,
locking and AI clients. The integration packages build on it:

| Package | Purpose |
| --- | --- |
| [`Lolitacoding.Nacos.Extensions.DependencyInjection`](https://www.nuget.org/packages/Lolitacoding.Nacos.Extensions.DependencyInjection) | `AddNacos(...)`, options binding and validation, client lifetime management. |
| [`Lolitacoding.Nacos.Extensions.Configuration`](https://www.nuget.org/packages/Lolitacoding.Nacos.Extensions.Configuration) | `AddNacosConfiguration(...)` configuration provider with hot reload. |
| [`Lolitacoding.Nacos.Extensions.ServiceDiscovery`](https://www.nuget.org/packages/Lolitacoding.Nacos.Extensions.ServiceDiscovery) | `AddNacosServiceDiscovery()` integration for `Microsoft.Extensions.ServiceDiscovery`. |
| [`Lolitacoding.Nacos.AspNetCore`](https://www.nuget.org/packages/Lolitacoding.Nacos.AspNetCore) | Automatic instance registration and deregistration for ASP.NET Core applications. |

## Quick start

Construction does not connect; call `ConnectAsync` before issuing requests.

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
await client.ConnectAsync();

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

The gRPC endpoint of Nacos defaults to the HTTP port plus 1000 (8848 → 9848); open both ports
when the server is behind a firewall. Set `Optional = true` to tolerate an unreachable server at
startup and serve configuration and service lists from the local cache until it returns.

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

NacosMcpServerDetail server = await client.AI.Mcp.GetServerAsync("weather", cancellationToken);
```

Reads and subscriptions are also documented in the
[quick start](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/quickstart.md#11-use-the-ai-registry).

## Observability

Traces and metrics are published under the source and meter name `Lolitacoding.Nacos`:

```csharp
using Lolitacoding.Nacos.Diagnostics;

NacosDiagnostics.ActivitySourceName;   // "Lolitacoding.Nacos"
NacosDiagnostics.MeterName;            // "Lolitacoding.Nacos"
```

## Documentation

- [Quick start](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/quickstart.md)
- [Configuration reference](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/configuration.md)
- [FAQ](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/faq.md)
- [Protocol notes](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/protocol-notes.md)
- [Java SDK parity](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/java-parity.md)

## License

[Apache-2.0](https://github.com/lolitacoding/nacos-dotnet/blob/main/LICENSE).
