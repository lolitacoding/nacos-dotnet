# Changelog

## Unreleased

## [AI-0.3.0](https://github.com/lolitacoding/nacos-dotnet/releases/tag/ai-v0.3.0) · 2027-01-02

The first `Lolitacoding.Nacos.Extensions.AI` release depends on the
`Lolitacoding.Nacos` 0.3.0 package. The four SDK packages and their existing
`v0.3.0` release remain unchanged; `ai-v0.3.0` publishes only the new adapter.

### Features and fixes

- Add `Lolitacoding.Nacos.Extensions.AI`, an optional .NET 11 adapter for
  `Microsoft.Extensions.AI` and `ModelContextProtocol.Core`. The main package retains registry
  access, resource models and subscriptions.
- Render Nacos prompts into chat messages with variable defaults and explicit missing-value
  errors. `UseNacosPrompt` adds the selected registry prompt to normal and streaming
  `IChatClient` requests and resolves labels on each request.
- Discover remote MCP servers through `NacosMcpClientFactory` and connect to their frontend
  SSE or streamable HTTP endpoints. Returned MCP SDK tools are executable `AIFunction`
  objects. A caller-owned `NacosMcpSession` exposes the SDK client and releases both SDK
  and HTTP transport resources on disposal. MCP HTTP credentials can be configured through
  a named client. `AddNacosAI` reuses the shared client and activates connections on demand.
- Preserve query strings in discovered MCP endpoint paths and export paths. Apply path and
  query separately so authentication, tenant and routing parameters reach the remote server,
  retaining existing percent escapes and queries when no query override is supplied.
- Add an AI adapter sample and package consumer verification. Extend package and Pages checks
  to include the new adapter while preserving the historical 0.3.0 package set.
- Enable Native AOT and trimming analyzers for the AI adapter. Add
  `Sample.ExtensionsAI.Aot` with JSON reflection disabled, covering HTTP registry reads,
  dynamic MCP tool discovery and invocation, normal function invocation and normal/streaming
  prompt middleware without external services. Document generated contracts for application DTOs
  and the independent AOT requirements of model providers.
- Verify the AI sample as a trimmed, self-contained Windows x64 application and a Linux x64
  Native AOT executable, both with JSON reflection disabled. The native executable reports
  dynamic code support disabled. Add Windows Native AOT publication and execution to CI.

### Local validation

- The Release solution build completed with zero warnings and errors. All 1,232 unit tests
  passed, including 36 MCP factory cases and 12 new endpoint-query regression cases.
- All 149 integration cases in the CI groups passed with no skips: 34 base cases each on
  Nacos 3.0.2, 3.2.4 and 3.3.0; 29 AI registry cases on 3.2.4; and 18 agent registry,
  HTTP publication and lock cases on 3.3.0. The Skill label test now waits for the
  separately propagated label before asserting its resolved version.
- The Windows x64 trimmed sample and Linux x64 Native AOT sample completed with JSON
  reflection disabled. The native executable also reported dynamic code support disabled.
- An isolated consumer restored the local AI 0.3.0 package with the published core 0.3.0
  package, then built and ran with zero warnings and errors. Its dependency graph contained
  the expected core and AI assemblies without the retired standalone DI package.
- AI-only package validation checks its `.nupkg` and `.snupkg` pair and runs an isolated
  consumer. Release notes are validated before publication, with a distinct `AI-0.3.0` entry
  so the historical SDK release notes are preserved.
- All 21 offline release-note regression cases, Pages checks, workflow lint and simulated
  SDK/AI release branches passed.

### CI validation

The [PR #8 workflow](https://github.com/lolitacoding/nacos-dotnet/actions/runs/53253999969)
passed all eight verification jobs on 2027-01-02. Its test reports confirmed 1,232 unit tests
and 149 integration cases passed with zero failures or skips. The Windows x64 Native AOT
job published and ran the AI smoke sample successfully, with both dynamic code support
and JSON reflection disabled.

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
