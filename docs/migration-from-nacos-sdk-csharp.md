# Migration from `nacos-sdk-csharp`

This guide targets `Lolitacoding.Nacos` 0.3.0 for .NET 11. Install the main package for direct
calls, DI, hosted startup and health checks. The Configuration, ServiceDiscovery and AspNetCore
adapters each bring in the main package. If the application already references the earlier
Lolitacoding DI package, remove it and rebuild. [Migration from 0.2.x](migration-to-0.3.0.md)

Exact type names in `nacos-sdk-csharp` vary by version.

| You used (`nacos-sdk-csharp`) | You use now (`Lolitacoding.Nacos`) |
| --- | --- |
| `NacosFactory.CreateConfigService(...)` | `client.Config` on a shared `NacosClient` |
| `NacosFactory.CreateNamingService(...)` | `client.Naming` on the same client |
| `INacosConfigService.GetConfigAsync(dataId, group, ct)` | `INacosConfigClient.GetConfigAsync(NacosConfigKey, ct)` |
| `PublishConfigAsync(dataId, content, group, type, ct)` | `PublishConfigAsync(NacosConfigKey, content, contentType, casMd5, ct)` |
| `RemoveConfigAsync(dataId, group, ct)` | `RemoveConfigAsync(NacosConfigKey, ct)` |
| `AddListener(dataId, group, callback)` | `AddListenerAsync(NacosConfigKey, callback, ct)` or `ListenAsync(NacosConfigKey, ct)` |
| `INamingService.RegisterInstanceAsync(serviceName, ip, port)` | `RegisterInstanceAsync(NacosServiceKey, NacosInstance)` |
| `GetAllInstancesAsync(serviceName, group, ct)` | `GetInstancesAsync(NacosServiceKey, cluster, healthyOnly, ct)` |
| `SubscribeAsync(serviceName, callback)` | `SubscribeAsync(NacosServiceKey, clusters, ct)` returning an `IAsyncEnumerable<NacosServiceChange>` |
| `NacosSdkOptions` / `NacosOptions` | `NacosOptions` |
| `AddNacosAspNet(...)` | `AddNacosServiceRegistration(...)` |
| `IConfigurationBuilder.AddNacosConfiguration(...)` | `AddNacosConfiguration(...)` with connection settings under `NacosConfigurationSourceOptions.Client` |

## One client, one connection per module

Create one root client per cluster and credential set. Use `await using` to release it after
the last operation and subscription.

```csharp
using Lolitacoding.Nacos;
using Lolitacoding.Nacos.Client;
using Lolitacoding.Nacos.Config;
using Lolitacoding.Nacos.Locking;
using Lolitacoding.Nacos.Naming;

await using NacosClient client = NacosClient.Create(new NacosOptions
{
    ServerAddresses = ["http://127.0.0.1:8848"],
});

INacosConfigClient config = client.Config;
INacosNamingClient naming = client.Naming;
INacosLockClient @lock = client.Lock;
```

Retrieving the module clients leaves them idle. The first operation opens the connection it
needs. Each active gRPC module has a distinct `module` label and stream, with shared HTTP and
authentication resources on the root. HTTP-only AI calls use HTTP directly. To preconnect just
Naming, use `await client.ConnectModulesAsync(NacosModules.Naming)`. Calling `ConnectAsync()` explicitly
preconnects both Config and Naming.

MCP, Prompt and RAD registry operations support transport selection. Use `Auto` to enable
fallback on supported reads. [Transport selection](protocol-notes.md#transport-selection-and-http-fallback)

## Host startup and shutdown

The main assembly provides the DI extensions. The container owns the shared root and disposes
it on shutdown. Use `AddNacos` alone for on-demand connections. For a Worker that needs a
connected Naming client before it can serve requests, add explicit startup and readiness.

```csharp
using Lolitacoding.Nacos;
using Lolitacoding.Nacos.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;

builder.Services.AddNacos(options => options.ServerAddresses = ["http://127.0.0.1:8848"]);
builder.Services.AddNacosHostedService(NacosModules.Naming);
builder.Services.AddHealthChecks().AddNacosHealthCheck(NacosModules.Naming);
```

The check reads local state and reports an inactive required module as down. Service discovery
and automatic Web registration both request Naming on the same host client. Web registration
publishes the bound address after startup and deregisters on graceful shutdown.

The configuration source can run before the container exists. It owns a Config-only client
with its own connection and authentication. Supply its settings separately from the host's
`NacosOptions`. [Bootstrap options](migration-to-0.3.0.md#bootstrap-settings)

```csharp
using Lolitacoding.Nacos.Extensions.Configuration;

builder.AddNacosConfiguration(source =>
{
    source.Client.ServerAddresses = ["http://127.0.0.1:8848"];
    source.DataIds = ["my-service.json"];
});
```

## Coordinates became records

Data ids, groups and namespaces are grouped into an immutable `NacosConfigKey`, and service names,
groups and namespaces into a `NacosServiceKey`. The namespace is optional on both, so the common
single-namespace deployment does not repeat the configured default on every call:

```csharp
var configKey = new NacosConfigKey("my-service.json", NacosConstants.DefaultGroup);
var serviceKey = new NacosServiceKey("order-service", NacosConstants.DefaultGroup);
```

Instances are an immutable `NacosInstance` rather than a mutable object with a service name and an
address. The service name lives on the key, not on the instance:

```csharp
var instance = new NacosInstance(
    ipAddress: "10.0.0.5",
    port: 8080,
    weight: 1.0,
    clusterName: "zone-a",
    metadata: new Dictionary<string, string> { ["version"] = "1.2.3" });
```

## Results instead of exceptions for "not found"

`GetConfigAsync` returns a `NacosConfigResult`, not a `string?`. A configuration that does not exist
sets `Exists` to `false` and `Content` to `null`; it is not reported as an error. An existing
configuration may store an empty or whitespace-only value, in which case `Exists` is `true` and
`Content` is that text — blank content is not treated as a missing configuration.

```csharp
NacosConfigResult result = await client.Config.GetConfigAsync(configKey);
if (result.Exists)
{
    Console.WriteLine(result.Content);
}
```

`result.FromLocalCache` tells you whether the value came from the failover snapshot because the
server was unreachable. In `nacos-sdk-csharp` that fallback was controlled separately and was easy
to miss.

## Listeners are async and disposable

The callback API returns an `IAsyncDisposable` handle, and the streaming API is an
`IAsyncEnumerable`:

```csharp
// Callback; dispose to stop.
await using IAsyncDisposable handle = await client.Config.AddListenerAsync(
    configKey, (change, ct) => { /* ... */ return Task.CompletedTask; });

// Stream.
await foreach (NacosConfigChange change in client.Config.ListenAsync(configKey, ct))
{
    Console.WriteLine(change.Content);
}
```

Change objects carry the whole result plus `PreviousMd5`. Duplicate notifications are suppressed by
comparing MD5 values, so a listener only runs when the value actually changed.

## Distributed locking

Locking is its own module on the client, `client.Lock`, and the lock is a server-side lease rather
than a local mutex. It is also the one module that needs a Nacos **3.3** server: the lock service a
3.2 server ships only acquires and releases, with neither renewal nor a wait queue, which
[the FAQ](faq.md#which-nacos-versions-are-supported) explains. The closest thing to
`NacosLock.lock()` is a lock handle that waits, renews and releases on its own:

```csharp
NacosLock nightlyLock = client.Lock.GetLock(
    new NacosLockKey("nightly-reindex"),
    new NacosLockOptions { LeaseDuration = TimeSpan.FromSeconds(15) });

await using NacosLockLease lease = await nightlyLock.AcquireAsync(ct);

// ... work ...

if (!lease.IsHeld)
{
    // The lease was lost while the work ran.
}
```

The two clients line up like this:

| Nacos Java client | here |
| --- | --- |
| `NacosLock.lock()` | `NacosLock.AcquireAsync` |
| `NacosLock.tryLock()` | `NacosLock.TryAcquireAsync(TimeSpan.Zero)` |
| `NacosLock.tryLock(time, unit)` | `NacosLock.TryAcquireAsync(wait)` |
| `NacosLock.unlock()` | `NacosLockLease.DisposeAsync` |
| `NacosLockService.getReentrantLock(key)` | `GetLock(new NacosLockKey(key, NacosLockTypes.Reentrant))` |
| `NacosLockService.getNonReentrantLock(key)` | `GetLock(new NacosLockKey(key, NacosLockTypes.NonReentrant))` |
| `NacosLockService.remoteTryLock` / `unLock` / `renew` | `INacosLockClient.AcquireAsync` / `ReleaseAsync` / `RenewAsync` |
| `NacosLockWatchdog` | internal, started and stopped with the lock |

What is worth knowing before using it:

- Ownership is per asynchronous **flow**, not per thread. Java keeps the reentrant count in a
  `ThreadLocal`, which says nothing about work that hops between threads; here a nested call from the
  flow that holds the lock re-enters. A lock type that forbids re-entrancy throws
  `LockRecursionException`, this client's counterpart of Java's `IllegalMonitorStateException` guard
  for the same case.
- Re-entering does not ask the server. Java sends one `ACQUIRE` per nesting level; here the depth is
  local, the server sees one acquisition, and a nested acquisition therefore cannot end up queued
  behind its own holder.
- `unlock()` is `DisposeAsync`, and it does not throw where Java's does. Releasing a lock this client
  no longer holds, or a release the server refuses, is logged rather than thrown out of a dispose —
  nothing useful can be done about it there, and the lease expires anyway. Disposing the same lease
  twice releases once, so the `await using` form and an explicit release cannot collide.
- `Ended` completes both when a lease is released and when it is lost, and `IsHeld` tells the two
  apart. That is the question a critical section should ask: was the lock still mine when the work
  finished?
- A renewal the server refuses, or one that never reaches it, is treated as losing the lock: the
  watchdog stops, `Ended` completes and `IsHeld` turns false, so the caller is told instead of being
  left to act on a lease the server has already dropped. Java's watchdog stops its own renewals and
  says nothing.
- The result is a value rather than a boolean: `NacosLockResult` carries the reentrant depth and the
  queue position, and a refused acquisition is an unsuccessful result rather than an exception.
  Exceptions are reserved for a request that could not be carried out at all — an unreachable
  server, a rejected token, a server that does not implement locking.
- The owner defaults to an identifier this client generates, which is the right default for a
  process acquiring its own locks. The low-level operations are for a lock that spans processes, or
  for renewing and releasing a lock this client did not take, where the owner has to be named.
- There is no fencing token. A holder whose lease expired can still act on what the lock guarded
  until it notices, so only guard work whose effects are idempotent or that checks its own lease
  before committing.

## Options are validated up front

`NacosClient.Create` validates options immediately and reports a missing address or incomplete
credential pair with `NacosConfigurationException`. DI validates the options when resolved.
Set `NacosOptions.Ram` for Aliyun MSE AccessKey/SecretKey authentication.
[Authentication options](configuration.md#authentication)

## Startup tolerance

`NacosOptions.Optional` defaults to `false`, so a failed preconnection stops startup. Set it to
`true` to allow background recovery. For the source's initial load, set `source.Client.Optional`.
If an explicit `IConfigurationRoot.Reload()` fails, the provider releases the candidate and
keeps the current data and subscriptions.

## Observability and AOT

Two capabilities that the older client does not offer in the same form:

- Traces and metrics are published under `Lolitacoding.Nacos` via `NacosDiagnostics`
  (`ActivitySource` + `Meter`). See the [quick start](quickstart.md#9-observability).
- The main package supports Native AOT for direct creation and both delegate and section-based
  `AddNacos` configuration. [AOT sample](../samples/Sample.Aot/Program.cs)

## What is intentionally not implemented (v1)

- The Nacos **admin/console API** (creating namespaces, managing users).
- **Publishing prompts, skills and agent specifications from the client.** For those three the client
  surface is the read path, exactly as it is in the official Java client; they are written through the
  Nacos admin API.
- **`${...}` placeholders in the address-server settings.** `NacosOptions.Endpoint` and its
  companions are used literally. Address-server discovery itself is supported; see
  [address-server discovery](configuration.md#address-server-discovery). The Nacos registry is a
  different thing: `Microsoft.Extensions.ServiceDiscovery` resolves service *names*, not the Nacos
  servers to talk to.
- Multi-targeting to `netstandard` / .NET 8 and below.
