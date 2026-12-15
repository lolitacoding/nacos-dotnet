# Lolitacoding.Nacos.Extensions.DependencyInjection

Dependency injection integration for [`Lolitacoding.Nacos`](https://www.nuget.org/packages/Lolitacoding.Nacos).
It registers the shared Nacos client and its feature clients in a `Microsoft.Extensions.DependencyInjection`
container, binds and validates options, and manages the connection with the host lifetime.

```shell
dotnet add package Lolitacoding.Nacos.Extensions.DependencyInjection
```

## Quick start

```csharp
using Lolitacoding.Nacos;
using Lolitacoding.Nacos.Config;
using Lolitacoding.Nacos.Extensions.DependencyInjection;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddNacos(options =>
{
    options.ServerAddresses = ["http://127.0.0.1:8848"];
    options.Namespace = "public";
    options.AppName = "my-service";
});

var app = builder.Build();

app.MapGet("/", async (INacosConfigClient config, CancellationToken ct) =>
{
    NacosConfigResult result = await config.GetConfigAsync(
        new NacosConfigKey("my-service.json", NacosConstants.DefaultGroup), ct);

    return result.Exists ? result.Content : "(not set)";
});

await app.RunAsync();
```

## Registration

`AddNacos` registers the following services as singletons:

- `NacosClient`, the shared client that owns the connection.
- `INacosConfigClient`, `INacosNamingClient`, `INacosLockClient` and `INacosAIClient`, each resolving
  to the corresponding client held by the shared `NacosClient`.
- An `IHostedService` that connects the shared client on startup and disposes it on shutdown.

There are three overloads:

```csharp
services.AddNacos(options => { /* configure in code */ });   // delegate
services.AddNacos(configuration.GetSection("Nacos"));       // bind a section
services.AddNacos();                                        // configured elsewhere
```

The section overload binds when `NacosOptions` is resolved, so it observes configuration added
later, including configuration loaded from Nacos itself. Options are validated when resolved; a
missing server address or an invalid setting fails with a clear `NacosConfigurationException`.

All `AddNacos` calls share the same registrations, so calling it more than once does not open a
second client or connection.

## HTTP client customization

Authentication uses a named `HttpClient`. Its name is exposed as
`NacosServiceCollectionExtensions.HttpClientName` (`"Lolitacoding.Nacos"`), so an application can
attach its own resilience or telemetry handlers:

```csharp
builder.Services.AddHttpClient(NacosServiceCollectionExtensions.HttpClientName)
    .AddStandardResilienceHandler();
```

## Documentation

- [Quick start](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/quickstart.md)
- [Configuration reference](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/configuration.md#nacosoptions)
- [FAQ](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/faq.md)

## License

[Apache-2.0](https://github.com/lolitacoding/nacos-dotnet/blob/main/LICENSE).
