# Quick start

This guide takes you from an empty project to a running application that reads configuration from
Nacos, watches it for changes, and registers itself for service discovery.

> These examples target .NET 11 (`net11.0`). Section 12 uses the new AI adapter, prepared
> separately at 0.3.0 and awaiting publication.
> [Upgrading from 0.2.x](migration-to-0.3.0.md)

## 1. Install the packages

Start with one package. For a console app calling the SDK directly, install the main package.
An unversioned install selects the latest stable release. To try a preview or local build,
append `--version` and the exact version available on your feed.
[Local package verification](releasing.md#package-verification)

```bash
dotnet add package Lolitacoding.Nacos
```

For an adapter, substitute its package ID in the command. Each adapter brings in the main
package. Combine adapters as needed, keeping all SDK package versions aligned.

| Package | Use it for |
| --- | --- |
| `Lolitacoding.Nacos` | Config, Naming, Lock and AI clients, DI, optional hosted startup and health checks. |
| `Lolitacoding.Nacos.Extensions.Configuration` | `builder.AddNacosConfiguration(...)` with hot reload. |
| `Lolitacoding.Nacos.Extensions.ServiceDiscovery` | `AddNacosServiceDiscovery()` for `Microsoft.Extensions.ServiceDiscovery`. |
| `Lolitacoding.Nacos.Extensions.AI` | Prompt messages and middleware, plus executable remote MCP tools for `Microsoft.Extensions.AI` (0.3.0 prepared for independent publication). |
| `Lolitacoding.Nacos.AspNetCore` | Automatic instance registration and deregistration. |

The gRPC endpoint of Nacos defaults to the HTTP port plus 1000 (8848 → 9848). Open both ports when
the server is behind a firewall.

## 2. Read and publish configuration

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

// The first read connects Config. The other modules stay idle.
await using NacosClient client = NacosClient.Create(options);

var key = new NacosConfigKey("my-service.json", NacosConstants.DefaultGroup);

NacosConfigResult current = await client.Config.GetConfigAsync(key);
Console.WriteLine(current.Exists ? current.Content : "(not set)");

// Publish or overwrite. The content type is metadata; it drives how a reader interprets the text.
await client.Config.PublishConfigAsync(key, """{"App":{"Greeting":"hello"}}""", contentType: "json");
```

`GetConfigAsync` returns a `NacosConfigResult`; inspect `Content` (may be `null`), `Exists`, `Md5`
and `FromLocalCache`. A missing configuration is not an error. A configuration that exists with an
empty or whitespace-only value has `Exists == true` and that text as its `Content`; only a missing
one has `Content == null`.

When you already hold a version and want to skip re-downloading it, pass its hash:
`GetConfigConditionalAsync(key, current.Md5!)`. The server answers `304` and the client returns the
copy from its local snapshot. The hash is only sent when that snapshot exists and matches it, so a
stale hash costs an ordinary read rather than an empty answer. Snapshots are kept by default
(`NacosConfigOptions.EnableLocalCache`).

Reuse the root client for the lifetime of the application. The `await using` scope releases its
connections and background work. To wait for Config before issuing any requests, use
`await client.ConnectModulesAsync(NacosModules.Config)`. The parameterless `ConnectAsync()` explicitly
connects both Config and Naming. Multiple callers share a module's first connection attempt.
Canceling a wait affects that caller only. Disposing the client cancels pending initialization.

`Optional = true` allows startup to continue during an outage. The client retries in the
background and can serve cached configuration and service lists when snapshots are available.

Against a server with authentication enabled, supply credentials (`UserName` and `Password`) and the
client logs in and refreshes the token for you. When the token comes from somewhere else, hand it
over instead — no login is sent:

```csharp
var options = new NacosOptions
{
    ServerAddresses = ["http://127.0.0.1:8848"],
    AccessToken = tokenFromTheSidecar,   // or AuthProvider = myProvider
};
```

The three sources are mutually exclusive. See
[configuration.md](configuration.md#authentication) for the trade-offs, including who owns and
refreshes the token.

## 3. React to configuration changes

Both an `IAsyncEnumerable` and a callback style are available.

```csharp
// Streaming style: the sequence never completes unless the token fires. The first item is the
// value currently known, so initialisation uses the same code path as later changes.
await foreach (NacosConfigChange change in client.Config.ListenAsync(key, cancellationToken))
{
    Console.WriteLine($"{change.Key} changed (previous md5: {change.PreviousMd5}):");
    Console.WriteLine(change.Content);
}

// Callback style: dispose the handle to stop listening.
await using IAsyncDisposable handle = await client.Config.AddListenerAsync(
    key,
    (change, ct) =>
    {
        Console.WriteLine($"New value: {change.Content}");
        return Task.CompletedTask;
    },
    cancellationToken);
```

Duplicate notifications are suppressed by comparing the MD5 of the new value with the last one
delivered, so a listener only fires when the value actually changed.

## 4. Register and discover services

A service-only application can use the same construction pattern with Naming as its first
operation. The registration below opens just Naming. To preconnect it, use
`await client.ConnectModulesAsync(NacosModules.Naming)` before registration.

```csharp
using Lolitacoding.Nacos;
using Lolitacoding.Nacos.Client;
using Lolitacoding.Nacos.Naming;

await using var client = NacosClient.Create(new NacosOptions
{
    ServerAddresses = ["http://127.0.0.1:8848"],
});
var service = new NacosServiceKey("order-service", NacosConstants.DefaultGroup);
var instance = new NacosInstance(
    ipAddress: "10.0.0.5",
    port: 8080,
    weight: 1.0,
    metadata: new Dictionary<string, string> { ["version"] = "1.2.3" });

await client.Naming.RegisterInstanceAsync(service, instance);

NacosServiceInfo info = await client.Naming.GetInstancesAsync(service);
foreach (NacosInstance available in info.HealthyInstances)   // healthy and enabled
{
    Console.WriteLine(available.Endpoint);   // host:port
}

await client.Naming.DeregisterInstanceAsync(service, instance);
```

To follow a service as instances come and go:

```csharp
await foreach (NacosServiceChange change in client.Naming.SubscribeAsync(service))
{
    Console.WriteLine($"{change.Key} now has {change.Instances.Count} instance(s).");
}
```

A long-lived process can ask what it is currently subscribed to. The answer is the client's own
subscription table, so it needs no connection and sends nothing:

```csharp
foreach (NacosServiceSubscription subscription in client.Naming.GetSubscribedServices())
{
    Console.WriteLine($"{subscription.Service} (clusters: {subscription.Clusters ?? "all"})");
}
```

Optional load-balancing helpers are provided but are not wired into the client:

```csharp
using Lolitacoding.Nacos.Naming;

INacosLoadBalancer balancer = new NacosRoundRobinLoadBalancer();          // equal weights
// INacosLoadBalancer balancer = new NacosWeightedRandomLoadBalancer();   // honours Weight
// INacosLoadBalancer balancer = new NacosClusterAwareLoadBalancer("zone-a");

NacosInstance? chosen = balancer.Select(info.HealthyInstances);
```

## 5. Dependency injection

### Use DI without a host

The main package supplies the `Lolitacoding.Nacos.Extensions.DependencyInjection` namespace.
This console program resolves a Config client and checks its status without connecting to Nacos.

```csharp
using Lolitacoding.Nacos.Config;
using Lolitacoding.Nacos.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;

var services = new ServiceCollection();
services.AddNacos(options => options.ServerAddresses = ["http://127.0.0.1:8848"]);
await using var provider = services.BuildServiceProvider();
INacosConfigClient config = provider.GetRequiredService<INacosConfigClient>();
Console.WriteLine(config.ServerStatus); // Down until the first operation or preconnection
```

`AddNacos` registers `NacosClient` and its `INacosConfigClient`, `INacosNamingClient`,
`INacosLockClient` and `INacosAIClient` singletons. The container owns the root client and
disposes it at shutdown. Choose one way to supply options.

```csharp
services.AddNacos(options => options.ServerAddresses = ["http://127.0.0.1:8848"]);
services.AddNacos(configuration.GetSection("Nacos")); // map a section at options resolution
services.AddNacos();                                  // options configured elsewhere
```

### Preconnect and publish readiness in a Worker

In a Worker project using `Microsoft.Extensions.Hosting`, specify which modules to preconnect at
startup and which must be connected for readiness. This Worker reports ready through a Config
outage as long as Naming stays connected. The publisher prints the result to the console.

```csharp
using Lolitacoding.Nacos;
using Lolitacoding.Nacos.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
builder.Services.AddNacos(options =>
{
    options.ServerAddresses = ["http://127.0.0.1:8848"];
    options.Optional = true;
});
builder.Services.AddNacosHostedService(NacosModules.Config | NacosModules.Naming);
builder.Services.AddHealthChecks().AddNacosHealthCheck(NacosModules.Naming);
builder.Services.AddSingleton<IHealthCheckPublisher, ConsolePublisher>();
using IHost host = builder.Build();
await host.RunAsync();

public sealed class ConsolePublisher : IHealthCheckPublisher
{
    public Task PublishAsync(HealthReport report, CancellationToken cancellationToken)
    {
        Console.WriteLine($"Nacos readiness: {report.Entries["nacos"].Status}");
        return Task.CompletedTask;
    }
}
```

`AddNacos` alone keeps the modules idle at host startup. `AddNacosHostedService()` defaults to
`NacosModules.None`. Repeated calls combine the selected modules into a single hosted service.
The default `Optional = false` makes a failed preconnection fail startup.

The check reads local state for the selected modules. Choose one or more of Config, Naming
and Lock. An inactive required module reports `Down`, so activate it at startup or explicitly
before gating traffic. HTTP-only AI resources have no persistent state for this check.
[Config Worker example](../samples/Sample.ConfigConsole/Program.cs)

### Service discovery with `Microsoft.Extensions.ServiceDiscovery`

`AddNacosServiceDiscovery()` requests Naming at host startup and adds an endpoint provider to
the standard discovery pipeline. Configure the host builder before calling `Build()`.

```csharp
using Lolitacoding.Nacos.Extensions.DependencyInjection;
using Lolitacoding.Nacos.Extensions.ServiceDiscovery;
using Microsoft.Extensions.DependencyInjection;

builder.Services.AddNacos(options => options.ServerAddresses = ["http://127.0.0.1:8848"]);
builder.Services.AddNacosServiceDiscovery();

builder.Services.AddHttpClient("orders", client => client.BaseAddress = new Uri("http+nacos://order-service"))
    .AddServiceDiscovery();

// Later, anywhere:
public sealed class OrderClient(IHttpClientFactory factory)
{
    public Task<HttpResponseMessage> GetAsync(CancellationToken ct) =>
        factory.CreateClient("orders").GetAsync("/orders/1", ct);
}
```

A URI may combine a transport scheme with `nacos` using `+`; the leading scheme decides the
protocol of the request and `nacos` selects the provider. A bare name such as `order-service`
resolves through Nacos as well, which is the default for an application whose services all live in
Nacos. Set `ResolveAllServices = false` to require an explicit scheme:

```csharp
builder.Services.AddNacosServiceDiscovery(options =>
{
    options.GroupName = "DEFAULT_GROUP";   // services carry no group in the URI
    // options.Cluster = "zone-a";         // restrict resolution to one cluster
    // options.ResolveAllServices = false; // only claim names with an explicit scheme
});
```

Resolution reuses the naming client, so it inherits its in-memory and on-disk failover: a service
that was resolved once still resolves after a restart during a control-plane outage, with
`NacosServiceInfo.FromLocalCache` set on the snapshot.

## 6. Use Nacos as an `IConfiguration` source

```csharp
using Lolitacoding.Nacos.Extensions.Configuration;

builder.AddNacosConfiguration(options =>
{
    options.Client.ServerAddresses = ["http://127.0.0.1:8848"];
    options.Client.Namespace = "public";
    options.Client.Optional = true;
    options.GroupName = "DEFAULT_GROUP";
    options.DataIds = ["shared.json", "my-service.json"];   // later overrides earlier
});
```

The provider creates its own Config-only client while building configuration. The host can use
those values to configure a different SDK client. Using Config in both places opens two Config
connections and may require separate logins. Host readiness observes only the host client.

The host overload routes source diagnostics through the application's logging. The initial load
and each applied change use events `4103` and `4104`. With a standalone `IConfigurationBuilder`,
pass `options.LoggerFactory` for diagnostics.

The source is appended, so it overrides sources added before it (for example `appsettings.json`).
JSON, YAML and Java-style `.properties` documents are flattened with the `:` separator, and the raw
document is always available under its own data id:

```csharp
string? nested = builder.Configuration["App:Greeting"];   // from {"App":{"Greeting":"hi"}}
string? raw    = builder.Configuration["my-service.json"]; // the whole document
```

Remote changes update values and signal reload tokens on the existing subscriptions. An explicit
`IConfigurationRoot.Reload()` creates a candidate client. Success replaces the previous client,
and a failed load preserves its data and subscriptions. [Configuration reference](configuration.md)

## 7. Automatic registration in ASP.NET Core

```csharp
using Lolitacoding.Nacos;
using Lolitacoding.Nacos.AspNetCore;
using Lolitacoding.Nacos.Extensions.DependencyInjection;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.Services.AddNacos(options =>
{
    options.ServerAddresses = ["http://127.0.0.1:8848"];
});

builder.Services.AddNacosServiceRegistration(options =>
{
    options.ServiceName = "my-api";
    options.GroupName = "DEFAULT_GROUP";
    // Ip and Port are inferred from the bound server addresses; override to change them.
    // options.Ip = "10.0.0.5";
    // options.Port = 8080;
    // options.HealthCheckPath = "/ready";
});
builder.Services.AddHealthChecks().AddNacosHealthCheck(NacosModules.Naming);
WebApplication app = builder.Build();
app.MapHealthChecks("/ready");
await app.RunAsync();
```

`AddNacosServiceRegistration` requests Naming, sharing the host's client and startup service
with service discovery. Once the server signals `ApplicationStarted`, the adapter publishes
its bound address. It deregisters during graceful shutdown. The application chooses its own
readiness policy. Here `/ready` reflects the host's Naming connection.

## 8. Native AOT

The main package is `IsAotCompatible`. `Sample.Aot` exercises direct creation, `AddNacos` with
a delegate and with an explicitly mapped configuration section, and the local health check.
Supply runtime objects such as `AuthProvider` and `Config.EncryptionProviders` in code.
The AI adapter is also AOT-compatible. Its
[dedicated smoke sample](../samples/Sample.ExtensionsAI.Aot/README.md) exercises HTTP registry
reads, MCP tools, normal function invocation and normal/streaming prompt middleware with
JSON reflection disabled.

```bash
dotnet publish samples/Sample.Aot -c Release -r win-x64
```

A Native AOT publish needs the platform C++ toolchain (the "Desktop development with C++" workload
on Windows). Trim and AOT analyzer warnings are errors in this repository, so a clean build is the
gate that runs on every pull request.

## 9. Observability

Traces and metrics are published under the name `Lolitacoding.Nacos`:

```csharp
using Lolitacoding.Nacos.Diagnostics;

Console.WriteLine(NacosDiagnostics.ActivitySourceName); // "Lolitacoding.Nacos"
Console.WriteLine(NacosDiagnostics.MeterName);          // "Lolitacoding.Nacos"
```

With OpenTelemetry:

```csharp
builder.Services.AddOpenTelemetry()
    .WithTracing(tracing => tracing.AddSource(NacosDiagnostics.ActivitySourceName))
    .WithMetrics(metrics => metrics.AddMeter(NacosDiagnostics.MeterName));
```

Spans: `Nacos.Client.Connect`, `Nacos.Client.Request`. Metrics:
`nacos.client.requests`, `nacos.client.request.duration`, `nacos.client.reconnects`,
`nacos.client.pushes`, `nacos.client.connection.state.changes`.

Run the [OpenTelemetry gateway sample](../samples/Sample.OpenTelemetry/README.md) alongside
`Sample.AspNetCore` to observe configuration reads, live updates, registration and HTTP service
discovery. It exports to the console and supports an OTLP collector through environment variables.

## 10. Take a distributed lock

`client.Lock` talks to the Nacos lock service, which is the one Nacos **3.3** introduced: the module a
3.2 server ships only acquires and releases, so renewing and waiting need a 3.3 server (the
[FAQ](faq.md#which-nacos-versions-are-supported) has the details). The lock is a lease the server
grants to an owner, so it has to be renewed to outlive the lease and released when the work is done —
`GetLock` returns a lock that does both by itself:

```csharp
using Lolitacoding.Nacos.Locking;

NacosLock nightlyLock = client.Lock.GetLock(
    new NacosLockKey("nightly-reindex"),

    // The server frees the lock on its own if this client dies, and the client renews it while it is
    // held: three times per lease, or every ten seconds, whichever is less often.
    new NacosLockOptions { LeaseDuration = TimeSpan.FromSeconds(15) });

// Waits for as long as it takes. TryAcquireAsync(wait) gives up instead and returns null, and
// TryAcquireAsync(TimeSpan.Zero) asks the server once without queueing.
await using NacosLockLease lease = await nightlyLock.AcquireAsync(cancellationToken);

// ... the work this lock protects ...

if (!lease.IsHeld)
{
    // A renewal failed while the work ran, so the lock may be somebody else's by now.
}
```

The lock is released when the last lease of the holder is disposed, which is the end of the scope
above. Re-entrancy is decided by the client rather than asked of the server: a nested call — or a
helper that takes the same lock — from the flow that already holds it returns another lease and only
increases a local count, and a lock type that forbids re-entrancy
(`NacosLockTypes.Mutex`, `NacosLockTypes.NonReentrant`) throws `LockRecursionException` instead of
deadlocking against itself.

Ownership follows the asynchronous flow, so *concurrent* work that must exclude the holder rather
than re-enter it — a task started while the lock is held inherits the flow — has to start in a flow
of its own, or use the low-level operations below with an owner of its own.

Three things are worth knowing before relying on this:

- The lease is a lease: a holder that dies loses its locks within one lease, and usually at once,
  because the connection carrying the renewals goes with it.
- There is no fencing token. A holder whose lease expired can still act on what the lock guarded, so
  a critical section whose effect must not outlive its lock checks `lease.IsHeld` before committing,
  or makes its effect idempotent.
- `IsHeld` turns false when the last lease is disposed, when the renewal fails, and when the client is
  disposed. `lease.Ended` completes for all of those, and is what a background task can wait on.

### Low-level access

The individual operations are on `client.Lock` as well, for the cases a lease does not cover: an
owner shared with another process, a renewal or release of a lock this client did not take, or an
acquisition that is abandoned somewhere other than the call that made it.

```csharp
NacosLockResult acquired = await client.Lock.AcquireAsync(key, new NacosLockAcquireOptions
{
    // Who holds the lock. The default is an identifier this client generates.
    Owner = "order-42-worker",

    // Join the server's first-in-first-out queue instead of failing immediately.
    WaitTime = TimeSpan.FromSeconds(30),

    // The server releases the lock on its own if this client dies.
    LeaseDuration = TimeSpan.FromSeconds(15),
});

if (!acquired.Success)
{
    // The queue ran out, or another owner holds the lock.
    Console.WriteLine(acquired.ErrorMessage);
    return;
}

try
{
    // ... the work this lock protects ...
    await client.Lock.RenewAsync(key, owner: "order-42-worker");
}
finally
{
    await client.Lock.ReleaseAsync(key, owner: "order-42-worker");
}
```

By default the first lock operation opens the Lock connection. To establish it at host startup,
call `builder.Services.AddNacosHostedService(NacosModules.Lock)`.

## 11. Use the AI registry

An AI-only application can read a server directly. The default MCP read opens the AI gRPC
connection. Config, Naming and Lock stay idle. An HTTP-only resource such as a Skill can be
read without gRPC. Use `AddNacos` alone in a host for the same on-demand behaviour.

`client.AI` reaches the AI registry, the part of Nacos that holds MCP servers, prompts, skills, agent
specifications and agents. This release covers the MCP server registry — reading a released server,
releasing one, following one, and publishing the address it is reachable at — the prompt registry, the
skill registry, the agent-specification registry, the A2A agent card registry and the RAD agent
registry, including the RAD watch that lets an agent be followed by push rather than by polling.

```csharp
using Lolitacoding.Nacos;
using Lolitacoding.Nacos.AI;
using Lolitacoding.Nacos.Client;

await using var client = NacosClient.Create(new NacosOptions
{
    ServerAddresses = ["http://127.0.0.1:8848"],
});
CancellationToken cancellationToken = CancellationToken.None;
// A read is a direct query: it reports what the server holds at that moment. The version is
// optional — leaving it out asks for the one the server currently serves.
NacosMcpServerDetail server = await client.AI.Mcp.GetServerAsync("weather", ct: cancellationToken);

foreach (NacosMcpTool tool in server.ToolSpec?.Tools ?? [])
{
    Console.WriteLine(tool.Name);
}

foreach (NacosMcpEndpointInfo endpoint in server.BackendEndpoints ?? [])
{
    Console.WriteLine($"{endpoint.Protocol}://{endpoint.Address}:{endpoint.Port}{endpoint.Path}");
}
```

A release publishes one version of a server. The version is what the release creates and what a later
read pins, so it is required, and the tools and resources travel as the MCP protocol's own objects:

```csharp
var specification = new NacosMcpServer
{
    Name = "weather",
    Protocol = NacosMcpProtocol.Streamable,
    Description = "Weather tools for the support agent.",
    VersionDetail = new NacosMcpVersionDetail { Version = "1.2.0", IsLatest = true },
    Version = "1.2.0", // the plain string older servers read
    RemoteServerConfig = new NacosMcpRemoteServiceConfig
    {
        ServiceRef = new NacosMcpServiceRef { ServiceName = "weather-backend" },
    },
};

var tools = new NacosMcpToolSpecification
{
    Tools = [new NacosMcpTool { Name = "forecast", Description = "Tomorrow's weather." }],
};

string? id = await client.AI.Mcp.ReleaseServerAsync(specification, tools, ct: cancellationToken);
```

Following a server is a subscription. Nacos pushes configuration and service changes but has no MCP
change notification, so the client keeps the last detail it read and re-reads the server on an
interval. The first element is the current state, so a consumer initialises and updates along one
path:

```csharp
await foreach (NacosMcpServerDetail change in
    client.AI.Mcp.SubscribeServerAsync("weather", ct: cancellationToken))
{
    Console.WriteLine($"{change.Name} {change.VersionDetail?.Version} (latest: {change.VersionDetail?.IsLatest})");
}
```

A server reached over the network is published as a Naming service, and its endpoint is an instance of
it, so it becomes discoverable and health checked like any other instance:

```csharp
await client.AI.Mcp.RegisterServerEndpointAsync("weather", "10.0.0.7", 8080, "1.2.0", cancellationToken);
```

A read or a release can also be served by the client OpenAPI, which is what an ingress that does not
expose the gRPC port needs:

```csharp
builder.Services.AddNacos(options =>
{
    options.ServerAddresses = ["http://127.0.0.1:8848"];
    options.AI.McpTransportMode = NacosAITransportMode.Http;
});
```

`McpTransportMode` overrides `TransportMode` for this registry alone, and `Http` serves a read or a
release over the OpenAPI without opening the AI gRPC connection. A read may fall back between
transports under `Auto`, but a release does not: a release that failed is reported rather than
re-sent, because the first attempt may already have created the version. Endpoint registration follows
the same setting: a gRPC publication lives as long as the connection, while an HTTP one is kept alive
by a heartbeat and expires after a timeout, and a publication keeps the transport that first owned it.

### Prompts

A prompt is a template plus the placeholders it uses. A read names a key and, optionally, a selector: a
version, or a label the server moves between versions. Leave both out and the server answers with
whatever version it labels `latest`; the version in the answer is the one that was resolved, so a label
can be read without knowing where it points.

```csharp
NacosPrompt prompt = await client.AI.Prompt.GetPromptAsync(
    "greeting", label: "stable", ct: cancellationToken);

Console.WriteLine(prompt.Version);    // the version the label resolved to
Console.WriteLine(prompt.Template);   // "Hello {{name}}"
Console.WriteLine(prompt.Md5);        // the content hash, for change detection
```

Following a prompt is the same kind of poll as following a server — Nacos pushes neither — with one
difference: a prompt that stops being served is reported, as a `null` element, because a missing prompt
cannot be confused with one that has not appeared yet.

```csharp
await foreach (NacosPrompt? change in
    client.AI.Prompt.SubscribePromptAsync("greeting", label: "stable", ct: cancellationToken))
{
    Console.WriteLine(change is null ? "(withdrawn)" : $"{change.Version}: {change.Template}");
}
```

The prompt registry is served from Nacos **3.2.0** on. There is no ability key for it, so the client
cannot refuse an older server up front: such a server answers a query with `RequestHandler Not Found`.

#### Choosing the transport

Prompt reads and MCP reads and releases exist on both transports. A deployment whose ingress only
exposes the OpenAPI can keep the AI gRPC connection closed:

```csharp
builder.Services.AddNacos(options =>
{
    options.ServerAddresses = ["http://127.0.0.1:8848"];
    options.AI.TransportMode = NacosAITransportMode.Http;
});
```

`Auto` is the middle ground: gRPC is tried first, and a read that cannot reach it is retried over
HTTP and served from there for 30 seconds before gRPC is tried again. `Grpc`, the default, never
falls back — a read fails when the connection does. `PromptTransportMode`, `McpTransportMode` and
`AgentTransportMode` override the choice for one module, so it can move without moving the rest. The
subscription cache is the same either way, including the disk snapshot.

An MCP release and a RAD agent publish are the exceptions to the fallback. A failed write is not
retried over the other transport, because the attempt may have reached the server and created the
version; the caller sees the failure and can decide. Under `Auto`, such a write is sent over HTTP
only while gRPC is known to be unreachable. Endpoint registration follows the same choice: an HTTP
publication is heartbeated at the interval the server returns and replayed when the server reports it
has forgotten the client.

### Skills

A skill is a directory — `SKILL.md` plus the files it refers to — and Nacos serves it as a ZIP archive
rather than as JSON. Reading one therefore needs a reachable HTTP endpoint and does not open the AI
connection at all:

```csharp
using System.IO.Compression;

NacosSkill skill = await client.AI.Skill.GetSkillAsync(
    "release-notes", label: "stable", ct: cancellationToken);

Console.WriteLine(skill.Version);   // the version the label resolved to
Console.WriteLine(skill.Md5);       // the published content hash

using var archive = new ZipArchive(new MemoryStream(skill.Archive.ToArray()));

foreach (ZipArchiveEntry entry in archive.Entries)
{
    // "release-notes/SKILL.md", "release-notes/reference/notes.txt", ...
    Console.WriteLine(entry.FullName);
}
```

The archive is checked before it is handed over: a body that is not a ZIP, or one whose entries would
extract outside the skill's directory, is refused rather than passed to an extractor. Following a
skill is the same poll as following a prompt, with the same `null` element for one that stopped being
served:

```csharp
await foreach (NacosSkill? change in
    client.AI.Skill.SubscribeSkillAsync("release-notes", ct: cancellationToken))
{
    Console.WriteLine(change is null ? "(withdrawn)" : change.Version);
}
```

One selector rule differs from a prompt's: a skill label that does not resolve is reported as a missing
version rather than answered with the latest one, so a typo is an error instead of a silent
substitution. Skills are served from Nacos **3.2.0** on, by `/v3/client/ai/skills`.

### Agent specifications

An agent specification is a package — a `manifest.json` that describes the worker plus the resource
files it loads — served as one JSON object rather than as an archive. Reading one is HTTP-only, like a
skill, so it does not open the AI connection either:

```csharp
NacosAgentSpec spec =
    await client.AI.AgentSpec.GetAgentSpecAsync("support-worker", ct: cancellationToken);

Console.WriteLine(spec.Version);   // the version the selector resolved to
Console.WriteLine(spec.Md5);       // the hash of the published content
Console.WriteLine(spec.Content);   // manifest.json, exactly as the registry stored it

foreach ((string key, NacosAgentSpecResource resource) in spec.Resource ?? [])
{
    // The key is the registry's identifier ("config_SOUL__md"); the path is the identifier below.
    Console.WriteLine($"{resource.ResourceIdentifier} -> {resource.Name}");
}
```


Two things about the shape are easy to get wrong. The version and the hash are **not in the payload** —
the server reports them in `X-Nacos-AgentSpec-Resolved-Version` and `X-Nacos-AgentSpec-Md5`, which is
why they are properties of the model. And the resource map is keyed by an identifier the registry
derives from the type and file name, so a file at `config/SOUL.md` is keyed `config_SOUL__md` and its
path is only in `resourceIdentifier` (`config::SOUL.md`).

Following one is the same poll as following a prompt, with the same `null` element for a specification
that stopped being served:

```csharp
await foreach (NacosAgentSpec? change in
    client.AI.AgentSpec.SubscribeAgentSpecAsync("support-worker", ct: cancellationToken))
{
    Console.WriteLine(change is null ? "(withdrawn)" : change.Version);
}
```

This is the one resource whose selector resolves a **label before a version**, which is the opposite
of a prompt's `version > label > latest`; an unknown label does not fail, it falls through to the
version and then to `latest`. Agent specifications are served from Nacos **3.2.0** on, by
`/v3/client/ai/agentspecs`.

### A2A agent cards

An agent card is how an A2A agent advertises itself: what it is, what it can do, and where to call
it. Unlike a skill or an agent specification it is served over the AI connection, so reading one
opens it:

```csharp
NacosAgentCardDetail card =
    await client.AI.AgentCard.GetAgentCardAsync("support-agent", ct: cancellationToken);

Console.WriteLine($"{card.Name} {card.Version} -> {card.Url}");

foreach (NacosAgentSkill skill in card.Skills ?? [])
{
    Console.WriteLine($"{skill.Id}: {skill.Name}");
}
```

Publishing a card is a release: the card carries its own version, and publishing the same name again
with a new version adds one rather than replacing what other agents are resolving. A card has to be
describable — either through `SupportedInterfaces`, where each entry names a URL, a binding and a
protocol version, or through the older `ProtocolVersion` + `PreferredTransport` + `Url` triple:

```csharp
var card = new NacosAgentCard
{
    Name = "support-agent",
    Version = "1.0.0",
    Description = "Answers support questions.",
    SupportedInterfaces =
    [
        new NacosAgentInterface
        {
            Url = "http://support-agent:8080/a2a",
            Transport = "JSONRPC",
            ProtocolBinding = "JSONRPC",
            ProtocolVersion = "0.2.5",
        },
    ],
};

await client.AI.AgentCard.ReleaseAgentCardAsync(
    card, registrationType: NacosAgentRegistrationType.Service, setAsLatest: true, ct: cancellationToken);
```

A card registered as a `SERVICE` is reached through the endpoints registered against it, because the
address of an agent that runs inside a Nacos-registered process is only known at runtime. The
declared interface is what the card falls back to while nothing is registered; once an endpoint is,
the registry assembles the card's address from it:

```csharp
await client.AI.AgentCard.RegisterAgentEndpointAsync(
    "support-agent",
    new NacosAgentEndpoint
    {
        Address = "10.0.0.7",
        Port = 9000,
        Path = "/a2a",
        Version = "1.0.0",          // the card version the endpoint serves — required
        ProtocolVersion = "0.2.5",
    },
    cancellationToken);
```

An endpoint must name the card version it serves, because the registration becomes an instance of a
service named after the pair. It also lives and dies with the connection that registered it, so it is
republished after a reconnect and a refused registration is not.

An agent reachable on several transports is published as one batch. The batch replaces the set this
client published for that version — a transport left out of it is withdrawn — so every endpoint in it
must serve the same version:

```csharp
await client.AI.AgentCard.RegisterAgentEndpointsAsync(
    "support-agent",
    [
        new NacosAgentEndpoint { Address = "10.0.0.7", Port = 9000, Path = "/a2a", Version = "1.0.0" },
        new NacosAgentEndpoint
        {
            Address = "10.0.0.7",
            Port = 9001,
            Path = "/a2a",
            Transport = "GRPC",
            Version = "1.0.0",
        },
    ],
    cancellationToken);
```

Following a card is the same poll as
following a prompt, with the same `null` element for one that stopped being served:

```csharp
await foreach (NacosAgentCardDetail? change in
    client.AI.AgentCard.SubscribeAgentCardAsync("support-agent", ct: cancellationToken))
{
    Console.WriteLine(change is null ? "(withdrawn)" : change.Version);
}
```

Agent cards are served from Nacos **3.1.0** on. The registry refuses a call only when the server
states that it has no agent registry, so an older server fails on the request itself.

### RAD agents

Nacos 3.3 adds a second agent contract, and it is a different surface rather than a newer card: an
agent is a versioned resource with metadata, call interfaces and runtime endpoints, published and
discovered the way the other AI resources are managed.

```csharp
using System.Text.Json;

NacosAgentVersionDetail published = await client.AI.Agent.PublishAgentAsync(
    new NacosAgentPublishRequest
    {
        AgentName = "support-agent",
        Version = "1.0.0",
        DisplayName = "Support agent",
        Tags = ["support"],
        CallInterfaces =
        [
            new NacosAgentCallInterface
            {
                Protocol = "a2a",
                ProtocolVersion = "0.2.5",
                DescriptorMediaType = "application/json",
                NativeDescriptor = JsonSerializer.SerializeToElement(new { name = "support-agent" }),
                EndpointSourceOrder = ["RUNTIME", "DECLARED"],
            },
        ],
    },
    cancellationToken);

Console.WriteLine(published.Status);   // "online" for a first version
```

A publish must carry either call interfaces or a `BasedOnVersion` to copy from, and never both. The
first version of an agent is submitted as it is published and the default pipeline puts it online, so
a discovery resolves it straight away; a later version is a draft until it is submitted.

Discovery is how a caller learns where to call the agent. The filter narrows the answer to the
endpoints the caller can actually use:

```csharp
NacosAgentDiscoveryResult discovered = await client.AI.Agent.DiscoverAgentAsync(
    new NacosAgentReference { AgentName = "support-agent", Label = "stable" },
    new NacosAgentDiscoveryFilter { Transports = ["JSONRPC"], EndpointSources = ["RUNTIME"] },
    cancellationToken);

foreach (NacosAgentCallInterface callInterface in discovered.CallInterfaces ?? [])
{
    Console.WriteLine($"{callInterface.Protocol} {callInterface.ProtocolVersion}");
}
```

Registering the endpoints an agent runs at is a batch, and the batch is what the registry replaces —
so a redeploy supersedes the previous set instead of accumulating beside it. The batch has to say
which agent versions its endpoints serve:

```csharp
await client.AI.Agent.RegisterEndpointsAsync(
    new NacosAgentEndpointBatch
    {
        AgentName = "support-agent",
        Protocol = "a2a",
        RuntimeVersion = "1.0.0",
        VersionRange = "[1.0.0,2.0.0)",
        Endpoints =
        [
            new NacosAgentRuntimeEndpoint { Uri = "http://10.0.0.7:9000/a2a", Transport = "JSONRPC" },
        ],
    },
    cancellationToken);
```

Searching browses the registry by name fragment, tags and protocols:

```csharp
NacosAgentPage<NacosAgentSummary> page = await client.AI.Agent.SearchAgentsAsync(
    new NacosAgentSearchRequest { AgentNameContains = "support", PageNo = 1, PageSize = 20 },
    cancellationToken);
```

A watch is the push half of discovery, so following an agent does not cost a read per interval:

```csharp
await foreach (NacosAgentDiscoveryResult? agent in client.AI.Agent.WatchAgentAsync(
    new NacosAgentReference { AgentName = "support-agent", Label = "stable" },
    ct: cancellationToken))
{
    Console.WriteLine(agent?.Version);   // null: the agent is not being served right now
}
```

The server pushes a hint when the answer *may* have changed rather than what it changed to, so the
client reads the state again and reports it only when the read found something different. The first
element is the current state and a later `null` element reports that the agent stopped being served,
which is why the element type is nullable. The watch ends when the server ends it for a reason — the
error is then raised from the enumeration — but an agent that is not published yet, or a connection
that dropped, is not a reason: the watch reports `null` and keeps watching.

The RAD registry is served from Nacos **3.3** on, and it is the one AI surface that will not guess:
a server has to state the RAD ability before anything is sent, and the watch is negotiated on its own
`radWatchV1` ability. A server that only has the A2A card contract is refused with the
not-implemented code rather than sent a payload it may not route.

A publish, a search and a discovery can also be served by the client OpenAPI, which is what an
ingress that does not expose the gRPC port needs:

```csharp
builder.Services.AddNacos(options =>
{
    options.ServerAddresses = ["http://127.0.0.1:8848"];
    options.AI.AgentTransportMode = NacosAITransportMode.Http;
});
```

`AgentTransportMode` overrides `TransportMode` for this registry alone. A search and a discovery are
reads and may fall back between transports under `Auto`, but a publish is not re-sent over the other
transport: the attempt that failed may already have created the version. Endpoint registration follows
the same setting, with the same heartbeat-and-TTL lifecycle as the MCP registry.

Five things are worth knowing before relying on this:

- The MCP registry is served from Nacos **3.0.3** on, the agent card registry from **3.1.0** on, the
  prompt, skill and agent-specification registries from **3.2.0** on, and the RAD agent registry and
  its watch from **3.3** on. An older server answers a query with `RequestHandler Not Found`, or, for
  RAD, is refused before anything is sent; the [FAQ](faq.md#which-nacos-versions-are-supported) says
  which server each module needs.
- `GetServerAsync` is a direct query, so it always reports the server's current state — and needs the
  server to be reachable. `SubscribeServerAsync` is the exception: it caches the last detail it read
  and re-reads the server every `NacosAIOptions.CacheRefreshInterval` (10 s by default), because there
  is no push to subscribe to. A failed re-read leaves the cached copy in place and is retried, so a
  watcher outlives a control-plane outage.
- An endpoint published over gRPC lives and dies with the connection that published it, so the client
  replays it after a reconnect, and the version it was published for is remembered so that removing it
  removes it from the service the registration used. An endpoint published over HTTP is a record the
  server keeps for the client id: the client heartbeats it, the server expires it after a timeout, and
  a `50404` answer makes every HTTP publication of the process register again.
- The AI gRPC connection carries the `ai` module label and a per-client `aiClientUuid`. To open
  it at startup, use `AddNacosHostedService(NacosModules.AI)`. This skips the handshake when
  all configurable resource transports are set to HTTP.
- A skill and an agent specification are read over HTTP rather than over that connection, so a caller
  that only reads or follows those never opens it. The HTTP path presents the same access token, in
  the `accessToken` header the client OpenAPI reads rather than as a bearer header. An agent card is
  the opposite: it is served over the AI connection, so reading one opens it.

`samples/Sample.AIRegistry` is a runnable host that resolves `INacosAIClient` and shows every one of
these resources, plus a subscription, in one place.

## 12. Use Microsoft.Extensions.AI

The first adapter release is prepared at 0.3.0 and depends on the published core 0.3.0
package. Until the AI package is published, install it from a local feed containing the
prepared package:

```sh
dotnet add package Lolitacoding.Nacos.Extensions.AI --version 0.3.0
```

Configure the shared client and register the adapter. Registration leaves connections idle:

```csharp
using Lolitacoding.Nacos.AI;
using Lolitacoding.Nacos.Extensions.AI;
using Lolitacoding.Nacos.Extensions.DependencyInjection;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;

var services = new ServiceCollection();
services.AddNacos(options => options.ServerAddresses = ["http://127.0.0.1:8848"]);
services.AddNacosAI();
await using ServiceProvider provider = services.BuildServiceProvider();

INacosAIClient ai = provider.GetRequiredService<INacosAIClient>();
ChatMessage greeting = await ai.Prompt.GetChatMessageAsync(
    "greeting",
    new Dictionary<string, string?> { ["name"] = "Ada" },
    label: "stable");

NacosMcpClientFactory factory = provider.GetRequiredService<NacosMcpClientFactory>();
await using NacosMcpSession session = await factory.ConnectAsync("weather");
IList<McpClientTool> tools = await session.Client.ListToolsAsync();
var chatOptions = new ChatOptions { Tools = [.. tools] };
```

The prompt template uses `{{name}}`; supplied arguments override the defaults in the registered
variable metadata. Missing values fail before a model request. `ToChatMessage()` also converts
a prompt already read through the registry. The default role is `System`; pass `ChatRole.User`
when the template contains a user message.

`ConnectAsync` resolves frontend endpoints first and connects through MCP SSE or streamable
HTTP. The returned `NacosMcpSession` exposes the SDK client through `Client` and owns both
the SDK session and HTTP transport resources. Its SDK tools already inherit `AIFunction`,
preserving MCP invocation behavior. Keep the session alive while its tools are in use, then
dispose the session with `await using`. To apply registry endpoint changes, dispose
the old session and connect again. Local `stdio` processes and plain HTTP/Dubbo execution are
outside this factory.

Supply an `IChatClient` from your chosen model provider, then compose the prompt middleware
and automatic tool invocation. Here `providerClient` is that provider and `provider` is the
service provider built above:

```csharp
using IChatClient chat = new ChatClientBuilder(providerClient)
    .UseNacosPrompt("assistant", options =>
    {
        options.Label = "stable";
        options.Arguments = new Dictionary<string, string?> { ["language"] = "English" };
    })
    .UseFunctionInvocation()
    .Build(provider);

ChatResponse response = await chat.GetResponseAsync(
    [new ChatMessage(ChatRole.User, "What is the weather in Hangzhou?")],
    chatOptions);
Console.WriteLine(response.Text);
```

The composed client owns its inner provider. Each normal or streaming request reads the
selected prompt, renders it and prepends a message without changing the caller's message list.
The next request picks up a moved label. Authentication for the remote MCP server can be
configured through the named HTTP client; see [configuration](configuration.md#microsoft-extensions-ai).
The [runnable sample](../samples/Sample.ExtensionsAI/README.md) renders a prompt and lists
remote tools without requiring model API credentials.

For Native AOT, use [Sample.ExtensionsAI.Aot](../samples/Sample.ExtensionsAI.Aot/README.md).
It runs against in-process HTTP fixtures with JSON reflection disabled and exercises core
registry serialization, MCP tools, normal function invocation and normal/streaming prompt
middleware.
The package enables AOT and trim analyzers. Pass JSON argument values or configure
[generated DTO contracts](configuration.md#ai-serialization-under-native-aot), and select
an AOT-compatible model provider for production.

## Next steps

- [Configuration reference](configuration.md) — every option, with defaults.
- [Migration to 0.3.0](migration-to-0.3.0.md).
- [Aspire orchestration](https://github.com/lolitacoding/aspire/blob/main/docs/nacos.md) — run Nacos with `Aspire.Hosting`.
- [Migration from `nacos-sdk-csharp`](migration-from-nacos-sdk-csharp.md).
- [FAQ](faq.md).
- [Protocol notes](protocol-notes.md).
