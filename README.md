# Lolitacoding.Nacos

Modern **.NET 11** client SDK for [Nacos](https://nacos.io) 3.x — configuration center,
service registration & discovery, distributed locking, and the AI registry.

[![CI](https://github.com/lolitacoding/nacos-dotnet/actions/workflows/ci.yml/badge.svg)](https://github.com/lolitacoding/nacos-dotnet/actions/workflows/ci.yml)
[![NuGet version](https://img.shields.io/nuget/v/Lolitacoding.Nacos.svg)](https://www.nuget.org/packages/Lolitacoding.Nacos)
[![NuGet downloads](https://img.shields.io/nuget/dt/Lolitacoding.Nacos.svg)](https://www.nuget.org/packages/Lolitacoding.Nacos)
[![License](https://img.shields.io/badge/license-Apache--2.0-blue.svg)](LICENSE)

## Install

In a .NET 11 project, the following command selects the latest stable main package on NuGet.
This branch also prepares the first `Lolitacoding.Nacos.Extensions.AI` release at **0.3.0**,
compatible with the published main package at **0.3.0**. The AI package has not yet been
published; use its local package feed until the independent AI release completes.
[Package verification](docs/releasing.md#package-verification)

```sh
dotnet add package Lolitacoding.Nacos
```

Install the main package for direct calls, DI or a Worker. Each adapter below brings in the
main package, so an application using just one adapter can install that adapter alone.
Use the same version for all SDK packages. When upgrading from 0.2.x, remove the old DI package
and rebuild. [Migration to 0.3.0](docs/migration-to-0.3.0.md)

For a local Nacos server, expose HTTP (8848) and client gRPC (9848).
[Quick start](docs/quickstart.md) · [Changelog](CHANGELOG.md)

## Why another Nacos client?

- **Only .NET 11.** No multi-targeting, no legacy `netstandard` shims — C# 15 unions turn a watch
  event into an exhaustive `switch`, runtime async hands `async` methods to the runtime instead of a
  generated state machine, and `System.Text.Json` source generation, `Span<T>`, `Channel<T>` and
  `TimeProvider` are used directly.
- **Native AOT and trimming.** CI publishes the main package's direct client, DI delegate and
  configuration-section paths with trim and AOT warnings as errors. The AI adapter also enables
  AOT and trim analyzers, with a dedicated reflection-disabled
  [AI smoke sample](samples/Sample.ExtensionsAI.Aot/README.md). [Core AOT sample](samples/Sample.Aot/Program.cs)
- **First-class .NET integration.** `IConfiguration`, dependency injection, `IHostedService`,
  `IHttpClientFactory`, and hot-reload through `IOptionsMonitor<T>`.
- **Nacos 3.x.** The transport speaks the Nacos gRPC protocol and the v3 HTTP OpenAPI for
  authentication. Encryption in transit is available by pointing `ServerAddresses` at `https://`.

## NuGet packages

| Project | Purpose |
| --- | --- |
| [`Lolitacoding.Nacos`](src/Lolitacoding.Nacos/README.md) | Config, Naming, Lock and AI clients, DI, options, named HTTP client, explicit hosted startup and health checks. |
| [`Lolitacoding.Nacos.Extensions.Configuration`](src/Lolitacoding.Nacos.Extensions.Configuration/README.md) | `IConfiguration` source with JSON, YAML and Properties parsing and hot reload. |
| [`Lolitacoding.Nacos.Extensions.ServiceDiscovery`](src/Lolitacoding.Nacos.Extensions.ServiceDiscovery/README.md) | Resolve service endpoints through `Microsoft.Extensions.ServiceDiscovery`. |
| [`Lolitacoding.Nacos.Extensions.AI`](src/Lolitacoding.Nacos.Extensions.AI/README.md) | Use Nacos prompts in `IChatClient` pipelines and discover executable remote MCP tools for `Microsoft.Extensions.AI`. |
| [`Lolitacoding.Nacos.AspNetCore`](src/Lolitacoding.Nacos.AspNetCore/README.md) | Register the Web server's bound address and deregister on shutdown. |

The prepared AI adapter can be installed from a feed containing the new package:

```sh
dotnet add package Lolitacoding.Nacos.Extensions.AI --version 0.3.0
```

## Quick start

### Configuration center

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

// The first read opens just the Config connection.
await using NacosClient client = NacosClient.Create(options);

var key = new NacosConfigKey("appsettings.json", NacosConstants.DefaultGroup);

// Read a value. A missing configuration is not an error: check result.Exists.
NacosConfigResult result = await client.Config.GetConfigAsync(key);
Console.WriteLine(result.Exists ? result.Content : "(not set)");

// Publish a value.
await client.Config.PublishConfigAsync(
    key, """{"Logging":{"LogLevel":"Debug"}}""", contentType: "json");

// React to changes. The sequence never completes unless the CancellationToken fires.
await foreach (NacosConfigChange change in client.Config.ListenAsync(key))
{
    Console.WriteLine($"{change.Key} (previous md5 {change.PreviousMd5}): {change.Content}");
}

// Follow a pattern instead of one key: the server keeps the matching set in sync, so this
// discovers configurations whose names the process does not know. It reports membership, not
// content - ListenAsync above is what follows a value. The union makes the four shapes
// exhaustive: an add, a modify, a remove, and the marker that ends the initial catch-up.
await foreach (NacosConfigWatchEvent item in
    client.Config.WatchAsync("feature.*", NacosConstants.DefaultGroup))
{
    switch (item)
    {
        case NacosConfigWatchAdded added:
            Console.WriteLine($"+ {added.Key}");
            break;
        case NacosConfigWatchModified modified:
            Console.WriteLine($"~ {modified.Key}");
            break;
        case NacosConfigWatchRemoved removed:
            Console.WriteLine($"- {removed.Key}");
            break;
        case NacosConfigWatchCompleted completed:
            Console.WriteLine($"{completed.GroupKeyPattern} is in sync");
            break;
    }
}
```

Configuration values can also be transformed on the way in and out. The built-in filter encrypts
data ids that start with `cipher-`: add an `INacosConfigEncryptionProvider` to
`options.Config.EncryptionProviders` and publish under `cipher-AES-...`; reads and pushed changes
arrive decrypted, while the server keeps the ciphertext and the wrapped key. For any other
transformation, implement `INacosConfigFilter` and add it with `client.Config.AddConfigFilter(...)`.

### Service registration and discovery

```csharp
using Lolitacoding.Nacos.Naming;

var service = new NacosServiceKey("order-service", NacosConstants.DefaultGroup);

await client.Naming.RegisterInstanceAsync(
    service,
    new NacosInstance(ipAddress: "10.0.0.5", port: 8080, weight: 1.0));

// One connection publishes one instance set per service, so several instances of the same service
// go out as one batch. A second single registration would replace the first instead of adding.
var payment = new NacosServiceKey("payment-service", NacosConstants.DefaultGroup);

await client.Naming.RegisterInstancesAsync(payment,
[
    new NacosInstance("10.0.0.6", 8080),
    new NacosInstance("10.0.0.7", 8080),
]);

NacosServiceInfo info = await client.Naming.GetInstancesAsync(service);
IReadOnlyList<NacosInstance> instances = info.HealthyInstances;

// Follow which services exist instead of one service's instances. The events name services;
// subscribe to one it reports when the instances matter.
await foreach (NacosServiceWatchEvent item in
    client.Naming.WatchAsync("order-*", NacosConstants.DefaultGroup))
{
    switch (item)
    {
        case NacosServiceWatchAdded added:
            Console.WriteLine($"+ {added.Service}");
            break;
        case NacosServiceWatchInstancesChanged changed:
            Console.WriteLine($"~ {changed.Service}");
            break;
        case NacosServiceWatchRemoved removed:
            Console.WriteLine($"- {removed.Service}");
            break;
        case NacosServiceWatchCompleted completed:
            Console.WriteLine($"{completed.GroupKeyPattern} is in sync");
            break;
    }
}

// Follow one service's instances, keeping only those that carry a label. The filter runs on the
// client, so the server sends every cluster and the subscription is still one per service.
var goldOnly = NacosInstanceSelectors.Metadata(
    new Dictionary<string, string> { ["tier"] = "gold" });

await foreach (NacosServiceChange change in
    client.Naming.SubscribeAsync(service, goldOnly).WithCancellation(ct))
{
    Console.WriteLine($"{change.Instances.Count} gold instances");
}

// List the services of a group one page at a time. Count is the group total; the names are bare.
NacosServiceListPage page = await client.Naming.GetServicesAsync(
    pageNo: 1, pageSize: 100, groupName: NacosConstants.DefaultGroup);
Console.WriteLine($"{page.Services.Count} of {page.Count} services");
```

### Dependency injection, startup and readiness

```csharp
using Lolitacoding.Nacos;
using Lolitacoding.Nacos.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;

builder.Services.AddNacos(options =>
{
    options.ServerAddresses = ["http://127.0.0.1:8848"];
    options.Namespace = "public";
});
```

`AddNacos` registers a container-owned `NacosClient` and its four module clients as singletons.
Resolving them leaves all connections idle. Each module opens its own gRPC connection on first
use, and HTTP-only AI requests use HTTP directly. To preconnect a manually created client,
call `await client.ConnectModulesAsync(NacosModules.Config)`. The parameterless `ConnectAsync()`
explicitly connects both Config and Naming.

In a generic Host, configure startup and readiness separately. This example preconnects two
modules and requires only Naming for readiness.

```csharp
builder.Services.AddNacosHostedService(NacosModules.Config | NacosModules.Naming);
builder.Services.AddHealthChecks().AddNacosHealthCheck(NacosModules.Naming);
```

The check reads local state. Choose Config, Naming or Lock, or combine them. An inactive
required module reports `Down` until activated. A Worker can publish the result through
`IHealthCheckPublisher`. [Worker example](samples/Sample.ConfigConsole/Program.cs)

### Configuration provider with hot reload

```csharp
using Lolitacoding.Nacos.Extensions.Configuration;

builder.AddNacosConfiguration(options =>
{
    options.Client.ServerAddresses = ["http://127.0.0.1:8848"];
    options.Client.Optional = true;
    options.DataIds = ["appsettings.json"];
});
```

The source loads before DI, owns a separate Config-only client and forwards diagnostics to
the host's logger. Using Config in the host as well opens a second Config connection and may
require a second login. Host health checks observe the host client only.

### Service discovery for `HttpClient`

```csharp
using Lolitacoding.Nacos.Extensions.DependencyInjection;
using Lolitacoding.Nacos.Extensions.ServiceDiscovery;
using Microsoft.Extensions.DependencyInjection;

builder.Services.AddNacos(options => options.ServerAddresses = ["http://127.0.0.1:8848"]);
builder.Services.AddNacosServiceDiscovery();

builder.Services.AddHttpClient("orders", client => client.BaseAddress = new Uri("http+nacos://order-service"))
    .AddServiceDiscovery();
```

Service discovery and Web registration both request Naming at host startup. Together they share
one Naming connection and leave readiness to the application.

The `+nacos` suffix selects the Nacos provider while `http` remains the protocol, and the resolved
instance address is substituted before the request is sent. A bare `order-service` URI resolves
through Nacos too; see the [quick start](docs/quickstart.md) and
[configuration reference](docs/configuration.md) for the options that scope resolution.

### Aspire orchestration

The separate Aspire integration runs Nacos from an AppHost. Its client integration at `a982eeb`
still references the 0.1.0 DI package. Check the client package's dependency graph before using
it with 0.3.0. [Aspire migration notes](docs/migration-to-0.3.0.md#aspire-consumers)

### Distributed locking

```csharp
using Lolitacoding.Nacos.Locking;

NacosLock nightlyLock = client.Lock.GetLock(
    new NacosLockKey("nightly-reindex"),
    new NacosLockOptions { LeaseDuration = TimeSpan.FromSeconds(15) });

await using NacosLockLease lease = await nightlyLock.AcquireAsync(cancellationToken);

// ... the work this lock protects ...

if (!lease.IsHeld)
{
    // The lease was lost while the work ran, so its effect may not have been exclusive.
}
```

`GetLock` returns a lock that waits for itself: the lease is renewed while it is held, released when
the lease is disposed, and a nested call from the same asynchronous flow re-enters instead of waiting
for itself. A lock type that forbids re-entrancy is refused with `LockRecursionException` rather than
deadlocking.

The lock is a lease the server grants to an owner, so it survives a caller that dies — usually
released at once, because the connection goes with the process. There is no fencing token, so a
critical section that must not outlive its lock checks `lease.IsHeld` before committing. The lock
connection opens on first use by default, and `client.Lock` also exposes the individual operations for a
caller that needs its own owner. See
[quick start §10](docs/quickstart.md#10-take-a-distributed-lock) for both forms.

The lock service this speaks to is the one Nacos **3.3** introduced. A 3.2 server's lock module only
acquires and releases, so renewals and queued waiting need a 3.3 server;
[the FAQ](docs/faq.md#which-nacos-versions-are-supported) says what happens without one.

### AI registry

```csharp
using Lolitacoding.Nacos.AI;

// What the server currently serves, with the tools, resources and endpoints it resolved.
NacosMcpServerDetail server = await client.AI.Mcp.GetServerAsync("weather", ct: cancellationToken);

foreach (NacosMcpTool tool in server.ToolSpec?.Tools ?? [])
{
    Console.WriteLine(tool.Name);
}

// Nacos has no MCP change push, so a subscription re-reads the server on the configured interval
// and yields the detail again whenever it changed.
await foreach (NacosMcpServerDetail change in
    client.AI.Mcp.SubscribeServerAsync("weather", ct: cancellationToken))
{
    Console.WriteLine(change.VersionDetail?.Version);
}

// A prompt read resolves the version the server currently points at — a version, a label, or latest —
// and a subscription is the same poll, with a null element reporting that the prompt is gone.
await foreach (NacosPrompt? prompt in
    client.AI.Prompt.SubscribePromptAsync("greeting", label: "stable", ct: cancellationToken))
{
    Console.WriteLine(prompt?.Template);
}

// A skill is a directory served as a ZIP archive, so the read hands back the archive together with
// the version it resolved to and the hash of the published content.
NacosSkill skill = await client.AI.Skill.GetSkillAsync("release-notes", ct: cancellationToken);

Console.WriteLine($"{skill.Version} ({skill.Md5}), {skill.Archive.Length} bytes");

// An agent specification is a package — a manifest plus the files the worker loads — served as one
// JSON object, with the version and the hash in the response headers rather than in the body.
NacosAgentSpec spec =
    await client.AI.AgentSpec.GetAgentSpecAsync("support-worker", ct: cancellationToken);

Console.WriteLine($"{spec.Version} ({spec.Md5}), {spec.Resource?.Count} resource(s)");
Console.WriteLine(spec.Content);   // the manifest, exactly as the registry stored it

// An agent card is how an A2A agent advertises itself; reading one opens the AI connection, and an
// endpoint registered against a service-backed card is what its address is assembled from.
NacosAgentCardDetail card =
    await client.AI.AgentCard.GetAgentCardAsync("support-agent", ct: cancellationToken);

Console.WriteLine($"{card.Name} {card.Version} -> {card.Url}");

// A RAD agent can be followed instead of polled. Nacos 3.3 pushes a hint when the answer may have
// changed, the client reads it again and reports only what the read found, and a null element says
// the agent stopped being served.
await foreach (NacosAgentDiscoveryResult? agent in client.AI.Agent.WatchAgentAsync(
    new NacosAgentReference { AgentName = "support-agent" }, ct: cancellationToken))
{
    Console.WriteLine(agent?.Version);
}
```

`client.AI` reaches the Nacos AI registry. This release covers the MCP server registry —
`GetServerAsync` reads one server, by name and optionally by version, `ReleaseServerAsync` publishes
one version of one with its tool list, `SubscribeServerAsync` follows one and reports the changes, and
`RegisterServerEndpointAsync` / `DeregisterServerEndpointAsync` publish the address a server is
reachable at — the prompt registry, where `GetPromptAsync` reads a prompt by version or by label and
`SubscribePromptAsync` follows one, the skill registry, where `GetSkillAsync` reads a skill's archive
`SubscribeSkillAsync` follows one, the agent-specification registry, where `GetAgentSpecAsync` reads
one version of a package and `SubscribeAgentSpecAsync` follows one, the A2A agent card registry, where
`GetAgentCardAsync` reads a card, `ReleaseAgentCardAsync` publishes one, `RegisterAgentEndpointAsync`
makes a service-backed agent callable, and `SubscribeAgentCardAsync` follows one, and the RAD agent
registry that Nacos 3.3 adds, where `PublishAgentAsync` publishes a version, `SearchAgentsAsync`
browses, `DiscoverAgentAsync` resolves where to call an agent, `RegisterEndpointsAsync` publishes
the addresses it runs at, and `WatchAgentAsync` follows one without polling — the server pushes a
hint when the answer may have changed rather than the answer itself. The MCP servers are the part the
transport and the models were built for first.

The models are the MCP protocol's own objects rather than a projection of them — a tool's JSON
Schema stays JSON, and MCP's `_meta` member keeps its underscore — because Nacos stores what it is
given and serves it back to MCP clients unchanged. A read is a direct query, so it reports the
server's current state and needs the server to be reachable; a subscription is the one operation with
a local copy, and an endpoint is a Naming instance rather than an AI record, so it is discovered and
health checked like any other instance. A prompt read is always the server's answer, including the
version a label resolves to, while a prompt subscription re-reads on the interval and therefore has
the same local copy an MCP subscription has. A subscription can also keep that copy on disk
(`AI.EnableLocalCache`, the shared `LocalCacheDirectory`), so a process that restarts while Nacos is
unreachable starts from what it last read; the official Java client keeps these caches in memory only,
and [the protocol notes](docs/protocol-notes.md#the-local-failover-cache) record the extension. A skill
and an agent specification are the two resources
read over HTTP rather than over the AI connection, because the server exposes them as OpenAPI
endpoints; both subscriptions are the same kind of poll, and both report a resource that stops being
served the way a prompt is. An agent specification is the one resource whose selector resolves a label
*before* a version, and whose version and hash are reported in the response headers rather than in the
payload — so a caller always learns which version it actually received. The RAD agent watch is the
one AI surface the server pushes to: a hint says the answer may have changed rather than what it
changed to, so the client reads again and reports nothing when the read found the state it already
had, and it re-reads after a reconnect rather than assuming its copy survived the outage.

The AI registry is served from Nacos **3.0.3** on, the agent card registry from **3.1.0** on, the
prompt, skill and agent-specification registries from **3.2.0** on, and the RAD agent registry and
its watch from **3.3** on;
[the FAQ](docs/faq.md#which-nacos-versions-are-supported)
says which server each module needs. The first AI operation that needs gRPC opens its connection
by default. It carries the `ai` module label plus the per-client identifier Nacos records with
everything the client publishes. See
[quick start §11](docs/quickstart.md#11-use-the-ai-registry) and `samples/Sample.AIRegistry`, which
reads every resource from a host and follows an MCP server.

### Microsoft.Extensions.AI

The new `Lolitacoding.Nacos.Extensions.AI` package adapts the registry to standard .NET AI
applications. `AddNacosAI()` registers a factory for caller-owned remote MCP sessions,
`ToChatMessage` renders a registered prompt and `UseNacosPrompt` prepends the selected
prompt to normal and streaming `IChatClient` requests.

```csharp
using Lolitacoding.Nacos.Extensions.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;

builder.Services.AddNacosAI();

// Resolve from the built application. Keep the session alive during tool execution.
NacosMcpClientFactory factory = app.Services.GetRequiredService<NacosMcpClientFactory>();
await using NacosMcpSession session = await factory.ConnectAsync("weather");
IList<McpClientTool> tools = await session.Client.ListToolsAsync();
var chatOptions = new ChatOptions { Tools = [.. tools] };
```

The session owns the SDK client and HTTP transport resources. Each MCP SDK tool is an
`AIFunction`. Supply your chosen model provider through `IChatClient`
and compose `UseFunctionInvocation()` to let the model call those tools. Connections open on
demand. See [quick start §12](docs/quickstart.md#12-use-microsoftextensionsai), the
[package README](src/Lolitacoding.Nacos.Extensions.AI/README.md) and the
[runnable sample](samples/Sample.ExtensionsAI/README.md). For Native AOT, use the
[dedicated AI sample](samples/Sample.ExtensionsAI.Aot/README.md). Custom CLR argument types
need generated JSON contracts, and the selected model provider must support AOT independently.

### Observability

```csharp
using Lolitacoding.Nacos.Diagnostics;

builder.Services.AddOpenTelemetry()
    .WithTracing(tracing => tracing.AddSource(NacosDiagnostics.ActivitySourceName))
    .WithMetrics(metrics => metrics.AddMeter(NacosDiagnostics.MeterName));
```

The [OpenTelemetry sample](samples/Sample.OpenTelemetry/README.md) runs a gateway and API with
live configuration, Nacos service discovery, readiness checks and console or OTLP export.

## Documentation

- [Quick start](docs/quickstart.md)
- [Migration to 0.3.0](docs/migration-to-0.3.0.md)
- [Configuration reference](docs/configuration.md)
- [Aspire orchestration](https://github.com/lolitacoding/aspire/blob/main/docs/nacos.md)
- [Migration from `nacos-sdk-csharp`](docs/migration-from-nacos-sdk-csharp.md)
- [FAQ](docs/faq.md)
- [Protocol notes](docs/protocol-notes.md) — upstream references for every protocol detail.
- [Java SDK parity](docs/java-parity.md) — what the official client has, what this one does, and why.
- [Performance](docs/performance.md) — repeatable load-balancer and real-server benchmarks.
- [Releasing](docs/releasing.md) — the tag format, the gates, and how a package reaches nuget.org.

## Website

The project site lives in [`site/`](site/) and is published by GitHub Pages from `main`:
<https://lolitacoding.github.io/nacos-dotnet/>. It is plain HTML and CSS with no build step —
see [`site/README.md`](site/README.md) for the layout and how a change reaches the site.

## Building

```bash
dotnet build -c Release
dotnet test tests/Lolitacoding.Nacos.Tests
```

Integration tests need Docker and run a real Nacos container:

```bash
docker compose -f tests/docker-compose.yml up -d
dotnet test tests/Lolitacoding.Nacos.IntegrationTests
```

## License

[Apache-2.0](LICENSE). The gRPC protocol definition in
`src/Lolitacoding.Nacos/Protocol/Proto/nacos_grpc_service.proto` is a verbatim copy of the
upstream file from [alibaba/nacos](https://github.com/alibaba/nacos), also Apache-2.0.
