# Changelog

## [0.3.0](https://github.com/lolitacoding/nacos-dotnet/releases/tag/v0.3.0) · 2026-12-31

This version targets **.NET 11** and **Nacos 3.x**. See the
[migration guide](https://github.com/lolitacoding/nacos-dotnet/blob/v0.3.0/docs/migration-to-0.3.0.md)
for the assembly, API and configuration changes.

### Breaking changes

- Remove the separate `Lolitacoding.Nacos.Extensions.DependencyInjection` package reference and
  rebuild consumers. The main package now supplies the DI extensions under the existing namespace.
- `AddNacos` registers one shared client. Modules connect on first use. Select startup connections
  explicitly with `AddNacosHostedService(NacosModules.Config | NacosModules.Naming)` or call
  `ConnectModulesAsync` on a client. The existing `ConnectAsync()` still connects Config and Naming.
- Import the DI extension namespace for `AddNacosHealthCheck` and pass the required modules.
  Checks read local Config, Naming and Lock status independently of startup selections.
- Move bootstrap connection settings under `NacosConfigurationSourceOptions.Client`. Each source
  owns its Config connection. An explicit reload replaces that client only after successful
  loading. Failed replacements preserve the active subscriptions and data.

### Lifecycle and deployment

- Share each module's first connection attempt across callers. Canceling one wait leaves other
  callers connected. After a finite retry budget is exhausted, an explicit preconnection restarts
  recovery and replays subscriptions.
- Shutdown drains pending handshakes, notifications, token refreshes, lock renewals and AI
  refreshes. Web shutdown also removes instances published by a retry after an initial failure.
- Service discovery and ASP.NET Core registration activate Naming. Configuration changes reuse
  the existing subscription. Client creation captures a snapshot of mutable settings.
- Bind configuration sections through explicit mappings compatible with Native AOT. Supply
  authentication and encryption provider instances in code.

### Local validation

- The Release solution build completed with zero warnings and errors. All 1,170 unit tests passed.
- All 149 integration cases in the existing CI matrix passed against real Nacos containers.
  The base suite passed 34 cases on each of 3.0.2, 3.2.4 and 3.3.0. The AI registry passed
  29 cases on 3.2.4, and the agent registry, HTTP publication and lock suite passed 18 on 3.3.0.
- The Linux x64 Native AOT sample read a document from Nacos 3.3.0 using the direct client.
  The DI delegate and section registration produced a healthy Config readiness check. The Worker
  logged its health and received a live configuration update.
- Local builds of `0.3.0-preview.1` and `0.3.0` each passed the four package-pair checks and four
  single-reference consumer runs. Offline Pages tests verified historical five-package releases,
  four-package releases and retention of the previous site when indexing fails.

### CI validation

The [development PR workflow](https://github.com/lolitacoding/nacos-dotnet/actions/runs/52958534051) passed
all eight verification jobs on commit `6c61c7a` on 2026-12-31. It completed the 1,170 unit tests,
149 integration cases, Windows x64 Native AOT publication, four package-pair checks and four
isolated consumer runs.

The [preview tag workflow](https://github.com/lolitacoding/nacos-dotnet/actions/runs/52961842439)
passed all ten jobs, including NuGet publication and the GitHub Release. All four
`0.3.0-preview.1` packages then passed isolated restore, Release build and runtime checks using
only nuget.org and a fresh package cache.

For the stable release, the approved API declarations were promoted to the four packages'
shipped baselines. The resulting Release solution build passed with zero warnings and errors,
and all 1,170 unit tests passed without skips. The local preview and stable package versions
above were produced with a MinVer override; published versions come from their release tags.

The [stable tag workflow](https://github.com/lolitacoding/nacos-dotnet/actions/runs/52970846295)
passed all ten jobs on commit `f7932b4`, including 1,170 unit tests, 149 integration cases,
Windows x64 Native AOT publication, four package-pair checks, four isolated consumer runs,
NuGet publication and the stable GitHub Release.

### Published packages and website

All four `0.3.0` package pages are available on nuget.org. Running
`tools/test-packages.ps1 -FromNuGet -Version 0.3.0` passed the four isolated consumers' restore,
Release build and runtime checks using only nuget.org and a fresh package cache. All builds
completed with zero warnings and errors, with no retired DI package or SDK version drift.

The [Pages deployment](https://github.com/lolitacoding/nacos-dotnet/actions/runs/52972855836)
completed after all four stable packages were indexed. The
[live website](https://lolitacoding.github.io/nacos-dotnet/) passed 55 checks covering the four
package links, both installation commands, tagged documentation, 0.3.0 content, static assets,
404 page, robots and sitemap. Browser checks also passed for theme switching, all four code
panels, arrow-key switching between code panels and installation-command copy feedback.

## [0.3.0-preview.1](https://github.com/lolitacoding/nacos-dotnet/releases/tag/v0.3.0-preview.1) · 2026-12-31

This preview targets .NET 11 and Nacos 3.x. Remove the standalone DI package and rebuild
against the main package. Choose startup modules with `AddNacosHostedService`, pass the modules
required for readiness to `AddNacosHealthCheck` and move configuration source connection settings
under `Client`. The four locally packed preview packages each passed a single-reference restore,
build and runtime check. The release preparation passed all eight PR CI verification jobs,
including 1,170 unit tests, 149 real-server integration cases and Windows x64 Native AOT
publication. The preview tag workflow also passed all release gates and published the four packages
and GitHub Release. Each published package passed an isolated restore, Release build and runtime
check using only nuget.org and a fresh package cache.
[Migration guide](https://github.com/lolitacoding/nacos-dotnet/blob/main/docs/migration-to-0.3.0.md)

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
