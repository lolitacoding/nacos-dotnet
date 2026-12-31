# Lolitacoding.Nacos.Extensions.Configuration

Load Nacos documents into `IConfiguration` and receive changes through `IChangeToken` and
`IOptionsMonitor<T>`. This package brings in the main Nacos client, Microsoft configuration
support and YamlDotNet.

```shell
dotnet add package Lolitacoding.Nacos.Extensions.Configuration
```

## Quick start

```csharp
using Lolitacoding.Nacos.Extensions.Configuration;

var builder = WebApplication.CreateBuilder(args);

builder.AddNacosConfiguration(options =>
{
    options.Client.ServerAddresses = ["http://127.0.0.1:8848"];
    options.Client.Namespace = "public";
    options.Client.ConnectionTimeout = TimeSpan.FromSeconds(5);
    options.GroupName = "DEFAULT_GROUP";
    options.DataIds = ["shared.json", "my-service.json"];   // later overrides earlier
});

var app = builder.Build();

string? nested = app.Configuration["App:Greeting"];    // from {"App":{"Greeting":"hi"}}
string? raw = app.Configuration["my-service.json"];    // the whole document

await app.RunAsync();
```

The source is appended, so it overrides sources added before it, such as `appsettings.json`.
JSON, YAML and Java-style `.properties` documents are flattened with the `:` separator, and the raw
document always remains available under its own data id.

When a document changes, the provider merges the values and signals its reload token using the
existing subscription. An explicit `IConfigurationRoot.Reload()` creates a candidate client and
replaces the previous client after all subscriptions succeed. A failed replacement throws,
disposes the candidate and leaves the original data and subscriptions active.

## Overloads and logging

- `builder.AddNacosConfiguration(...)` on `IHostApplicationBuilder` connects the provider's
  diagnostics to the host's logging through a deferred logger factory. The initial load and every
  applied change are logged without extra wiring.
- `builder.Configuration.AddNacosConfiguration(...)` is for cases without a host. Pass
  `options.LoggerFactory` if you want the source's warnings to be visible.
- Both builders accept a configuration delegate or an `IConfigurationSection`. The section must
  already be populated when the source is added.

## Client ownership

Each provider owns a Config-only client and its subscriptions. Building configuration can supply
settings for a separate host client registered with `AddNacos`. The two clients may use different
clusters, credentials and timeouts. If the host also uses Config, budget for two Config connections
and potentially two logins. The host's readiness check observes only its own client. Disposing a
configuration root closes its providers' clients. The container owns the host client.

## Options

In 0.3.0, move `ServerAddresses`, `Namespace`, `UserName`, `Password`, `LocalCacheDirectory`
and `Optional` under `Client` on `NacosConfigurationSourceOptions` or in your source section.

| Property | Default | Notes |
| --- | --- | --- |
| `Client` | `new NacosOptions()` | Configure `ServerAddresses` or `Endpoint`. Supports TLS, port offsets, authentication, timeouts and cache settings. |
| `GroupName` | `"DEFAULT_GROUP"` | Group the data ids belong to. |
| `DataIds` | empty | Required. Later data ids override earlier ones. |
| `LoggerFactory` | `null` | Logger factory for provider diagnostics. |

`Client.Optional` defaults to `false`. Set it to `true` to tolerate missing subscriptions during the
first load. Explicit replacement still requires a successful load. Supply `Client.AuthProvider`,
`Client.Config.EncryptionProviders` and `LoggerFactory` in code.

## Documentation

- [Quick start](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/quickstart.md)
- [Configuration reference](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/configuration.md#nacosconfigurationsourceoptions)
- [FAQ](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/faq.md)

## License

[Apache-2.0](https://github.com/lolitacoding/nacos-dotnet/blob/main/LICENSE).
