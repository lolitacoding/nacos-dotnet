# Changelog

## [0.2.0](https://github.com/lolitacoding/nacos-dotnet/releases/tag/v0.2.0) · 2026-12-29

This release targets **.NET 11** and **Nacos 3.x**.

```sh
dotnet add package Lolitacoding.Nacos --version 0.2.0
```

- Preserve zero-weight naming instances and exclude them from traffic selection. Apply the current
  query's cluster, health and enabled filters when serving an in-memory or on-disk failover list.
- Add `AddHealthChecks().AddNacosHealthCheck()` for ASP.NET Core readiness, with the approved
  public API included in the shipped baseline.
- Add an OpenTelemetry gateway sample covering service discovery, live configuration, traces
  and metrics through the console and an optional OTLP collector.
- Add reproducible load-balancer and real-server performance benchmarks and document the Java
  SDK compatibility review, including the remaining RAD capability diagnostic gap.

## 0.2.0-preview.1 · 2026-12-29

- Preserve zero-weight naming instances and exclude them from traffic selection. Apply the current
  query's cluster, health and enabled filters when serving an in-memory or on-disk failover list.
- ASP.NET Core applications can use `AddHealthChecks().AddNacosHealthCheck()` to report readiness
  from the shared Config and Naming connections. The sample exposes this check at `/ready`.
- Add an OpenTelemetry gateway sample that calls the ASP.NET Core API through Nacos, reads live
  configuration and exports traces and metrics to the console and an optional OTLP collector.
- Add reproducible load-balancer and real-server performance benchmarks, and pin the Java SDK
  compatibility review to its upstream source commit.

## [0.1.0](https://github.com/lolitacoding/nacos-dotnet/releases/tag/v0.1.0) · 2026-12-25

The first stable release of Lolitacoding.Nacos targets **.NET 11** and **Nacos 3.x**.

```sh
dotnet add package Lolitacoding.Nacos --version 0.1.0
```

### Features

- Read, publish and watch configuration. Bind changes to `IConfiguration` and `IOptionsMonitor<T>`.
- Register instances and resolve service names through `HttpClient` with `http+nacos://`.
- Acquire renewable lock leases and queue for ownership on Nacos 3.3 or later.
- Discover MCP servers, prompts, skills, agent specifications and A2A cards. Watch RAD agents on Nacos 3.3 or later.
- Configure TLS or mutual TLS and export traces and metrics through OpenTelemetry.

### Changes since preview.5

- Retry transient configuration reads during concurrent writes.
- Release the previous configuration subscriptions when the provider reloads.
- Probe idle gRPC connections and reconnect after a timeout.

### Packages and compatibility

[Core](https://www.nuget.org/packages/Lolitacoding.Nacos/0.1.0) · [Dependency injection](https://www.nuget.org/packages/Lolitacoding.Nacos.Extensions.DependencyInjection/0.1.0) · [Configuration](https://www.nuget.org/packages/Lolitacoding.Nacos.Extensions.Configuration/0.1.0) · [Service discovery](https://www.nuget.org/packages/Lolitacoding.Nacos.Extensions.ServiceDiscovery/0.1.0) · [ASP.NET Core](https://www.nuget.org/packages/Lolitacoding.Nacos.AspNetCore/0.1.0)

The release passed 1,093 unit tests, 140 integration test executions across five jobs, and a Windows x64 Native AOT publish. The base suite ran against Nacos 3.0.2, 3.2.4 and 3.3.0.

[Quick start](https://github.com/lolitacoding/nacos-dotnet/blob/v0.1.0/docs/quickstart.md) · [Server requirements](https://github.com/lolitacoding/nacos-dotnet/blob/v0.1.0/docs/faq.md#which-nacos-versions-are-supported) · [Release checks](https://github.com/lolitacoding/nacos-dotnet/actions/runs/51758739053)
