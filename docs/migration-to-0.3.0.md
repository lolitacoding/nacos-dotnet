# Migrating from 0.2.x to 0.3.0

Remove the separate DI reference, upgrade the packages you use together and rebuild every
consumer, including class libraries. The preview and stable builds use the same migration steps.
Use the exact preview version during evaluation and `0.3.0` for the stable release.

```shell
dotnet remove package Lolitacoding.Nacos.Extensions.DependencyInjection
dotnet add package Lolitacoding.Nacos --version 0.3.0
```

Each of the three adapters also brings in the main package. Keep just the adapters you need.
Check `dotnet package list --include-transitive` and the application's publish directory for
`Lolitacoding.Nacos.Extensions.DependencyInjection`. Upgrade any library still pulling it in.
The old DLL and the new main DLL define the same DI extension type. Mixing them can cause
ambiguous calls. Assembly identity changes require recompilation even where the using survives.
The old package remains available for older applications. Version 0.3.0 has no DI shim or forwarders.

## Public API and assembly map

In this table, `N` stands for `Lolitacoding.Nacos`, `DI` for
`Lolitacoding.Nacos.Extensions.DependencyInjection`, `Web` for `Lolitacoding.Nacos.AspNetCore`,
`Configuration` for `Lolitacoding.Nacos.Extensions.Configuration` and `Discovery` for
`Lolitacoding.Nacos.Extensions.ServiceDiscovery`. The namespace columns give the using directives.

| Public surface | Old assembly | Old namespace | New assembly | New namespace | Call in 0.3.0 |
| --- | --- | --- | --- | --- | --- |
| `NacosServiceCollectionExtensions` and `HttpClientName` | DI | DI | N | DI | Keep the using and the named client `"Lolitacoding.Nacos"` |
| `AddNacos()` | DI | DI | N | DI | Register services, supply options separately |
| `AddNacos(Action<NacosOptions>)` | DI | DI | N | DI | Configure in code, including runtime providers |
| `AddNacos(IConfigurationSection)` | DI | DI | N | DI | Map settings at options resolution |
| `AddNacosHostedService` | — | — | N | DI | `AddNacosHostedService(NacosModules modules = NacosModules.None)` |
| `NacosHealthChecksBuilderExtensions.AddNacosHealthCheck` | Web | Web | N | DI | Supply `NacosModules requiredModules` before `name = "nacos"`, `failureStatus = null` and `tags = null` |
| `NacosModules` | — | — | N | N | Flags `None = 0`, `Config = 1`, `Naming = 2`, `Lock = 4`, `AI = 8` |
| `NacosClient.ConnectAsync(CancellationToken ct = default)` | N | N.Client | N | N.Client | Explicitly connect Config and Naming as before |
| `NacosClient.ConnectModulesAsync(NacosModules modules, CancellationToken ct = default)` | — | — | N | N.Client | Combine flags, use `None` to skip |
| `NacosClient.GetServerStatus(NacosModules module)` | — | — | N | N.Client | Read one of Config, Naming or Lock |
| `NacosConfigurationSourceOptions` and `AddNacosConfiguration` | Configuration | Configuration | Configuration | Configuration | Move client settings under `Client` |
| `AddNacosServiceRegistration` and registration options | Web | Web | Web | Web | Keep the Web using for automatic registration |
| `AddNacosServiceDiscovery` | Discovery | Discovery | Discovery | Discovery | Keep the discovery using |

The old DI assembly's entire shipped surface moves into the main assembly. The Web baseline
records removal of both the health extension class and method. The Configuration baseline records
the removed accessors and new `Client` property. The internal hosted service has no public type to migrate.

## Startup and readiness

```csharp
using Lolitacoding.Nacos;
using Lolitacoding.Nacos.Extensions.DependencyInjection;

builder.Services.AddNacos(builder.Configuration.GetSection("Nacos"));
builder.Services.AddNacosHostedService(NacosModules.Config | NacosModules.Naming);
builder.Services.AddHealthChecks().AddNacosHealthCheck(NacosModules.Naming);
```

This restores the previous startup selection and only requires Naming to serve traffic. For the
old readiness policy pass both flags to the check. A check reads local state only. A required
module reports `Down` until connected, so activate it during startup or explicitly in your own code.
The default failure status is `Unhealthy`. Empty, unknown and AI check selections are invalid.
AI can run over HTTP with no persistent gRPC state. The status query rejects multiple flags.

`AddNacos` alone leaves each module idle until used. Hosted selections combine by union on one
client. Client creation captures an options snapshot. Later edits apply to newly created clients.
The distinct method name preserves the meaning of `ConnectAsync(default)`.
Service discovery and Web registration each request Naming. Web registration still waits
for the server's actual listening addresses. AI preconnection skips gRPC when all configurable
resource transports use HTTP. HTTP-only operations never require a preliminary connection.
The connection timeout defaults to ten seconds. A required connection failure stops startup by
default. Setting `Optional = true` allows background recovery. Canceling one wait leaves the shared
attempt available to other callers. Client disposal cancels initialization and drains owned work.
Dispose manually created roots with `await using` and let DI dispose the root it creates.

## Bootstrap settings

The following changes apply to both the options delegate and configuration keys. The host's
`AddNacos` section still uses `NacosOptions` directly.

| 0.2.x source setting | 0.3.0 source setting | Section key |
| --- | --- | --- |
| `ServerAddresses` | `Client.ServerAddresses` | `Client:ServerAddresses:0`, … |
| `Namespace` | `Client.Namespace` | `Client:Namespace` |
| `UserName` | `Client.UserName` | `Client:UserName` |
| `Password` | `Client.Password` | `Client:Password` |
| `LocalCacheDirectory` | `Client.LocalCacheDirectory` | `Client:LocalCacheDirectory` |
| `Optional` | `Client.Optional` | `Client:Optional` |
| `GroupName`, `DataIds` | `GroupName`, `DataIds` | `GroupName`, `DataIds:0`, … |
| `LoggerFactory` | `LoggerFactory` | Delegate only |

```csharp
builder.AddNacosConfiguration(source =>
{
    source.Client.ServerAddresses = ["http://127.0.0.1:8848"];
    source.Client.ConnectionTimeout = TimeSpan.FromSeconds(5);
    source.DataIds = ["application.json"];
});
```

The source accepts full `NacosOptions`, including TLS, endpoint discovery and authentication.
Section mapping uses explicit conversions for AOT. Supply `AuthProvider` and
`Config.EncryptionProviders` in code. The source owns a Config-only client created before DI.
A host using Config as well has two Config connections and potentially two authentication flows.
Host readiness observes only its own client. A remote update refreshes values and signals change.
Explicit `IConfigurationRoot.Reload()` loads a candidate and replaces the active client on success.
A failed replacement throws and preserves the original data and subscriptions, including when
`Client.Optional` tolerated an initial outage.

## Aspire consumers

The [Aspire integration at a982eeb](https://github.com/lolitacoding/aspire/tree/a982eeb)
pins the 0.1.0 DI package in the client integration and sample service. Its `AddNacosClient`
calls `AddNacos` using the retained namespace. Migrating that repository requires replacing the
package reference, moving the sample's bootstrap settings under `Client` and choosing any required
startup connections explicitly. Check the integration version before combining these packages.
