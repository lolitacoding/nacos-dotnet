# Lolitacoding.Nacos.Extensions.Configuration

An `IConfiguration` provider for [`Lolitacoding.Nacos`](https://www.nuget.org/packages/Lolitacoding.Nacos)
with hot reload through `IChangeToken` and `IOptionsMonitor<T>`.

```shell
dotnet add package Lolitacoding.Nacos.Extensions.Configuration
```

## Quick start

```csharp
using Lolitacoding.Nacos.Extensions.Configuration;

var builder = WebApplication.CreateBuilder(args);

builder.AddNacosConfiguration(options =>
{
    options.ServerAddresses = ["http://127.0.0.1:8848"];
    options.Namespace = "public";
    options.GroupName = "DEFAULT_GROUP";
    options.DataIds = ["shared.json", "my-service.json"];   // later overrides earlier
    options.Optional = true;
});

var app = builder.Build();

string? nested = app.Configuration["App:Greeting"];    // from {"App":{"Greeting":"hi"}}
string? raw = app.Configuration["my-service.json"];    // the whole document

await app.RunAsync();
```

The source is appended, so it overrides sources added before it, such as `appsettings.json`.
JSON, YAML and Java-style `.properties` documents are flattened with the `:` separator, and the raw
document always remains available under its own data id.

Changes reload the configuration and fire `IOptionsMonitor<T>` and `IOptionsSnapshot<T>` updates
without a restart.

## Overloads and logging

- `builder.AddNacosConfiguration(...)` on `IHostApplicationBuilder` connects the provider's
  diagnostics to the host's logging through a deferred logger factory. The initial load and every
  applied change are logged without extra wiring.
- `builder.Configuration.AddNacosConfiguration(...)` is for cases without a host. Pass
  `options.LoggerFactory` if you want the source's warnings to be visible.
- All overloads accept either a configuration delegate or an `IConfigurationSection`; the section
  must already be populated when the source is added.

The configuration provider owns its own Nacos client rather than reusing the dependency-injection
client, because configuration is read while the container is still being built.

## Options

`NacosConfigurationSourceOptions` provides:

| Property | Default | Notes |
| --- | --- | --- |
| `ServerAddresses` | empty | Required. One or more Nacos server addresses. |
| `Namespace` | `"public"` | Namespace (tenant) the data ids are read from. |
| `GroupName` | `"DEFAULT_GROUP"` | Group the data ids belong to. |
| `DataIds` | empty | Required. Applied in order; later data ids override earlier ones. |
| `Optional` | `false` | When `true`, an unreachable server is tolerated at startup. When `false`, a failed initial read aborts startup. |
| `LocalCacheDirectory` | `null` | Directory for failover snapshots; the last known value is served when the server is unreachable. |
| `UserName` / `Password` | `null` | Credentials for a secured Nacos server. |
| `LoggerFactory` | `null` | Logger factory for provider diagnostics. |

## Documentation

- [Quick start](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/quickstart.md#6-use-nacos-as-an-iconfiguration-source)
- [Configuration reference](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/configuration.md#nacosconfigurationsourceoptions)
- [FAQ](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/faq.md)

## License

[Apache-2.0](https://github.com/lolitacoding/nacos-dotnet/blob/main/LICENSE).
